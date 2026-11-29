using System.Data;
using System.Data.Common;

namespace Struo.Infrastructure.Persistence;

/// <summary>
/// Follows, for one inner client, whether the command running now tried to open its connection and
/// whether the open succeeded. An open is reported in two ways: SqlSugar calls the connection check hooks
/// around it on PostgreSQL, SQL Server and SQLite, and opens the connection of an async MySQL or MariaDB
/// command without them, where only the connection's <see cref="DbConnection.StateChange"/> shows it.
/// Both signals feed the same two flags.
/// </summary>
internal sealed class ConnectionOpenTracker
{
    private readonly object _gate = new();
    private DbConnection? _watched;
    private bool _attempted;
    private bool _opened;

    /// <summary>A command is about to run: the flags start clear, and the connection's state changes are followed.</summary>
    public void CommandStarting(IDbConnection? connection)
    {
        lock (_gate)
        {
            Clear();
            Watch(connection);
        }
    }

    /// <summary>The driver is about to open <paramref name="connection"/> for the running command.</summary>
    public void OpenStarting(IDbConnection? connection)
    {
        lock (_gate)
        {
            _attempted = true;
            _opened = false;
            Watch(connection);
        }
    }

    /// <summary>The open of the running command's connection succeeded.</summary>
    public void OpenSucceeded()
    {
        lock (_gate) _opened = true;
    }

    /// <summary>The command finished without an error.</summary>
    public void CommandFinished()
    {
        lock (_gate) Clear();
    }

    /// <summary>True when the failing command tried to open its connection and did not get one. Clears the flags.</summary>
    public bool TakeOpenFailed()
    {
        lock (_gate)
        {
            var failed = _attempted && !_opened;
            Clear();
            return failed;
        }
    }

    /// <summary>Applies one state change of the followed connection.</summary>
    internal void ConnectionStateChanged(ConnectionState current)
    {
        lock (_gate)
        {
            if (current is ConnectionState.Connecting or ConnectionState.Open) _attempted = true;
            if (current is ConnectionState.Open) _opened = true;
        }
    }

    private void Clear()
    {
        _attempted = false;
        _opened = false;
    }

    // The client replaces its connection object now and then; the subscription follows the current one.
    private void Watch(IDbConnection? connection)
    {
        if (connection is not DbConnection dbConnection || ReferenceEquals(dbConnection, _watched)) return;
        if (_watched is not null) _watched.StateChange -= OnStateChange;
        dbConnection.StateChange += OnStateChange;
        _watched = dbConnection;
    }

    private void OnStateChange(object sender, StateChangeEventArgs e) => ConnectionStateChanged(e.CurrentState);
}
