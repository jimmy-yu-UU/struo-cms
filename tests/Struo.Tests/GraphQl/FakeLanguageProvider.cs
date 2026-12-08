using Struo.Application.Localization;
using Struo.Domain.Localization;

namespace Struo.Tests.GraphQl;

// The enabled languages of the GraphQL executor tests: en (default) and zh-TW.
internal sealed class FakeLanguageProvider : ILanguageProvider
{
    private static readonly string[] Codes = ["en", "zh-TW"];

    public Task<IReadOnlyList<LanguageInfo>> GetEnabledAsync() =>
        Task.FromResult<IReadOnlyList<LanguageInfo>>(Codes.Select((c, i) => new LanguageInfo(c, c, i == 0, true, i)).ToList());

    public Task<string> DefaultCodeAsync() => Task.FromResult(Codes[0]);

    public async Task<bool> IsEnabledAsync(string code) => await CanonicalizeAsync(code) is not null;

    public Task<string?> CanonicalizeAsync(string code) =>
        Task.FromResult(Codes.FirstOrDefault(c => string.Equals(c, code, StringComparison.OrdinalIgnoreCase)));

    public void Invalidate() { }
}
