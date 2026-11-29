using AwesomeAssertions;
using SqlSugar;
using Struo.Domain.Query;
using Struo.Infrastructure.Identity;
using Struo.Infrastructure.Persistence;
using Struo.Infrastructure.Query;
using Struo.Tests.Support;
using Xunit;

namespace Struo.Tests.Persistence;

/// <summary>
/// An ordinary command error (missing table, missing column, duplicate key) is never reported as an
/// unavailable database. Runs on the backend selected by STRUO_TEST_BACKEND (SQLite by default), because
/// the drivers differ in what they do to the connection when a command fails.
/// </summary>
public sealed class DatabaseUnavailableBackendTests
{
    [SugarTable("unavailable_probe")]
    private sealed class NarrowProbe
    {
        [SugarColumn(IsPrimaryKey = true)] public int Id { get; set; }
    }

    [SugarTable("unavailable_probe")]
    private sealed class WideProbe
    {
        [SugarColumn(IsPrimaryKey = true)] public int Id { get; set; }

        public string? Extra { get; set; }
    }

    public enum Operation { List, Count, Any, Insert }

    public static TheoryData<Operation, bool> OperationsOutsideAndInsideATransaction()
    {
        var data = new TheoryData<Operation, bool>();
        foreach (var operation in Enum.GetValues<Operation>())
        {
            data.Add(operation, false);
            data.Add(operation, true);
        }
        return data;
    }

    public static TheoryData<bool> OutsideAndInsideATransaction => new() { false, true };

    private static (ITestDatabase Database, ISqlSugarClient Client) NewClient()
    {
        var database = TestBackend.CreateUnitDatabase();
        var client = SqlSugarClientFactory.Create(database.Options(), new TestCurrentUserAccessor(Guid.Empty));
        return (database, InnerClientPinned.To(client));
    }

    private static Task Run(ISqlSugarClient db, Operation operation) => operation switch
    {
        Operation.List => db.Queryable<Role>().ToListAsync(),
        Operation.Count => db.Queryable<Role>().CountAsync(),
        Operation.Any => db.Queryable<Role>().AnyAsync(),
        Operation.Insert => db.Insertable(NewRole()).ExecuteCommandAsync(),
        _ => throw new ArgumentOutOfRangeException(nameof(operation), operation, null),
    };

    private static Role NewRole() => new() { Id = Guid.NewGuid(), Name = "r-" + Guid.NewGuid().ToString("N") };

    private static Task<Exception?> Capture(ISqlSugarClient db, bool inTransaction, Func<Task> command) =>
        inTransaction
            ? Record.ExceptionAsync(() => new TransactionRunner(db).InTransactionAsync(command))
            : Record.ExceptionAsync(command);

    private static void AssertOrdinaryFailure(Exception? thrown)
    {
        thrown.Should().NotBeNull();
        thrown.Should().NotBeOfType<DatabaseUnavailableException>();
        DatabaseUnavailable.IsMatch(thrown!).Should().BeFalse(thrown!.ToString());
    }

    [Theory]
    [MemberData(nameof(OperationsOutsideAndInsideATransaction))]
    public async Task A_missing_table_is_not_unavailable(Operation operation, bool inTransaction)
    {
        var (database, db) = NewClient();
        using (database)
        using (db)
        {
            AssertOrdinaryFailure(await Capture(db, inTransaction, () => Run(db, operation)));
        }
    }

    [Fact]
    public async Task A_missing_column_is_not_unavailable_and_the_client_still_works()
    {
        var (database, db) = NewClient();
        using (database)
        using (db)
        {
            db.CodeFirst.InitTables<NarrowProbe>();

            AssertOrdinaryFailure(await Record.ExceptionAsync(() => db.Queryable<WideProbe>().ToListAsync()));

            (await db.Queryable<NarrowProbe>().CountAsync()).Should().Be(0);
        }
    }

    [Theory]
    [MemberData(nameof(OutsideAndInsideATransaction))]
    public async Task A_duplicate_key_is_a_unique_violation_and_not_unavailable(bool inTransaction)
    {
        var (database, db) = NewClient();
        using (database)
        using (db)
        {
            db.CodeFirst.InitTables<Role>();
            var name = "dup-" + Guid.NewGuid().ToString("N");
            await db.Insertable(new Role { Id = Guid.NewGuid(), Name = name }).ExecuteCommandAsync();

            var thrown = await Capture(db, inTransaction, () =>
                db.Insertable(new Role { Id = Guid.NewGuid(), Name = name }).ExecuteCommandAsync());

            AssertOrdinaryFailure(thrown);
            UniqueViolation.IsMatch(thrown!).Should().BeTrue(thrown!.ToString());
        }
    }

    [Fact]
    public async Task The_next_command_after_a_failed_one_outside_a_transaction_succeeds()
    {
        var (database, db) = NewClient();
        using (database)
        using (db)
        {
            AssertOrdinaryFailure(await Record.ExceptionAsync(() => db.Queryable<Role>().ToListAsync()));

            db.CodeFirst.InitTables<Role>();

            (await db.Queryable<Role>().CountAsync()).Should().Be(0);
        }
    }
}
