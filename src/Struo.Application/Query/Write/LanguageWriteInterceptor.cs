// src/Struo.Application/Query/Write/LanguageWriteInterceptor.cs
using Struo.Application.Localization;

namespace Struo.Application.Query;

/// <summary>
/// The <c>language</c> collection's write rules: inside the write transaction every language row is locked
/// first, so concurrent language writes run one after the other, and then the invariants are checked (a
/// violation rolls the transaction back and answers 409 for a duplicate code, 400 otherwise). The request's
/// language cache is dropped once the write is committed.
/// </summary>
public sealed class LanguageWriteInterceptor(ILanguageCollectionRules rules, ILanguageProvider languages)
    : IItemWriteInterceptor, IInTransactionPreWrite
{
    private const string CollectionName = "language";

    public bool AppliesTo(string collection) =>
        string.Equals(collection, CollectionName, StringComparison.OrdinalIgnoreCase);

    // Trash and restore do not change the invariants' inputs, so only the other operations lock and check.
    private static bool ChecksInvariants(ItemWriteContext context) =>
        context.Operation is not (ItemWriteOperation.Trash or ItemWriteOperation.Restore);

    // First statement of the transaction: with every row locked, the later of two concurrent writes reads
    // the earlier one's committed rows when it checks the invariants.
    Task IInTransactionPreWrite.BeforeWriteInTransactionAsync(ItemWriteContext context, CancellationToken ct) =>
        ChecksInvariants(context) ? rules.LockLanguageRowsAsync(ct) : Task.CompletedTask;

    public Task InTransactionAsync(ItemWriteContext context, CancellationToken ct) =>
        ChecksInvariants(context) ? rules.EnsureInvariantsAsync(ct) : Task.CompletedTask;

    public Task AfterCommitAsync(ItemWriteContext context, CancellationToken ct)
    {
        if (context.Changed) languages.Invalidate();
        return Task.CompletedTask;
    }
}
