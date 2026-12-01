// =============================================================================
// TicketFlow Race Demo
// -----------------------------------------------------------------------------
// Shows what happens when 50 people try to buy the last 5 seats AT THE SAME TIME,
// using four different ways of writing the "buy one seat" code:
//
//   A) Naive read-then-write      -> broken: overselling / lost updates
//   B) Optimistic concurrency     -> safe: "UPDATE ... WHERE xmin = <what I read>", retry
//   C) Pessimistic locking        -> safe: "SELECT ... FOR UPDATE" inside a transaction
//   D) Atomic conditional UPDATE  -> safe: "UPDATE ... SET sold = sold + 1 WHERE sold < capacity"
//
// It uses its OWN database (ticketflow_race_demo) on the Docker Postgres, so it
// never touches the real TicketFlow data.
//
// Run:  dotnet run --project samples/TicketFlow.RaceDemo
// Needs: docker compose up -d   (Postgres on localhost:5433)
// Credentials: POSTGRES_USER / POSTGRES_PASSWORD environment variables, or the
//              repo's .env file (found automatically). Nothing is hard-coded.
// =============================================================================

using System.Diagnostics;
using Npgsql;
using NpgsqlTypes;

const int Capacity = 5;
const int Buyers = 50;
const string DemoDatabase = "ticketflow_race_demo";

var (user, password) = ReadCredentials();
var port = Environment.GetEnvironmentVariable("RACE_DB_PORT") ?? "5433";
var baseConnection = new NpgsqlConnectionStringBuilder
{
    Host = "localhost",
    Port = int.Parse(port),
    Username = user,
    Password = password,
    MaxPoolSize = 100 // 50 buyers each need their own connection at the same time
};

await EnsureDemoDatabaseAsync(baseConnection);
baseConnection.Database = DemoDatabase;
var connectionString = baseConnection.ConnectionString;

Console.WriteLine($"Race demo: {Buyers} buyers, {Capacity} seats, each buyer wants 1 seat.");
Console.WriteLine(new string('=', 78));

await RunScenarioAsync("A) Naive read-then-write", NaiveBuyAsync);
await RunScenarioAsync("B) Optimistic (xmin check + retry)", OptimisticBuyAsync);
await RunScenarioAsync("C) Pessimistic (SELECT ... FOR UPDATE)", PessimisticBuyAsync);
await RunScenarioAsync("D) Atomic conditional UPDATE", AtomicBuyAsync);

return;

// -----------------------------------------------------------------------------
// Scenario runner
// -----------------------------------------------------------------------------

async Task RunScenarioAsync(string name, Func<NpgsqlConnection, BuyStats, Task<bool>> buyOneSeat)
{
    await ResetSeatsAsync();

    var stats = new BuyStats();
    var startGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

    // Create all 50 buyers first. Each opens its own connection, then waits at the
    // "start gate" so they all hit the database at (almost) the same moment.
    var buyers = Enumerable.Range(0, Buyers).Select(async _ =>
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await startGate.Task;
        try
        {
            return await buyOneSeat(connection, stats);
        }
        catch (Exception ex)
        {
            Interlocked.Increment(ref stats.Errors);
            Console.WriteLine($"   buyer error: {ex.GetType().Name}: {ex.Message}");
            return false;
        }
    }).ToList();

    await Task.Delay(200); // give every buyer time to open its connection
    var stopwatch = Stopwatch.StartNew();
    startGate.SetResult(); // GO!
    var results = await Task.WhenAll(buyers);
    stopwatch.Stop();

    var succeeded = results.Count(ok => ok);
    var finalSold = await ReadSoldAsync();

    // OVERSOLD: we told more people "you got a seat" than seats exist.
    // LOST UPDATES: the number of happy buyers doesn't match what the DB recorded.
    string verdict;
    if (succeeded > Capacity || finalSold > Capacity)
    {
        verdict = "OVERSOLD";
    }
    else if (succeeded != finalSold)
    {
        verdict = "LOST UPDATES";
    }
    else
    {
        verdict = "OK";
    }

    Console.WriteLine(name);
    Console.WriteLine($"   buyers told 'success': {succeeded,3}   final sold in DB: {finalSold,3}   capacity: {Capacity}   => {verdict}");
    Console.WriteLine($"   retries: {stats.Retries}   gave up after max retries: {stats.GaveUp}   errors: {stats.Errors}   time: {stopwatch.ElapsedMilliseconds} ms");
    Console.WriteLine(new string('-', 78));
}

// -----------------------------------------------------------------------------
// A) NAIVE: read the count, decide in C#, write the new count back.
//    Between our SELECT and our UPDATE, other buyers do the same thing with the
//    same old value. Everybody thinks there is a seat, and their writes overwrite
//    each other ("lost update").
// -----------------------------------------------------------------------------
async Task<bool> NaiveBuyAsync(NpgsqlConnection connection, BuyStats stats)
{
    var (sold, capacity, _) = await ReadSeatAsync(connection);
    if (sold >= capacity)
    {
        return false; // sold out
    }

    await SimulateWorkAsync(); // e.g. calling a payment API: widens the race window

    await using var update = new NpgsqlCommand("UPDATE seats SET sold = @sold WHERE id = 1", connection);
    update.Parameters.AddWithValue("sold", sold + 1); // based on a value that may be stale!
    await update.ExecuteNonQueryAsync();
    return true;
}

// -----------------------------------------------------------------------------
// B) OPTIMISTIC: read the row AND its version (Postgres' hidden "xmin" column,
//    which changes on every update). Only update if the version is still the one
//    we read. If someone else changed the row first, our UPDATE matches 0 rows:
//    re-read and try again. No locks are held while we "think".
// -----------------------------------------------------------------------------
async Task<bool> OptimisticBuyAsync(NpgsqlConnection connection, BuyStats stats)
{
    const int maxAttempts = 10;

    for (var attempt = 1; attempt <= maxAttempts; attempt++)
    {
        var (sold, capacity, version) = await ReadSeatAsync(connection);
        if (sold >= capacity)
        {
            return false; // sold out: no point retrying
        }

        await SimulateWorkAsync();

        await using var update = new NpgsqlCommand(
            "UPDATE seats SET sold = sold + 1 WHERE id = 1 AND xmin = @version", connection);
        update.Parameters.Add(new NpgsqlParameter<uint>("version", NpgsqlDbType.Xid) { TypedValue = version });

        if (await update.ExecuteNonQueryAsync() == 1)
        {
            return true; // nobody changed the row since we read it: our write wins
        }

        // Someone else won the race. Wait a little (random "jitter" so the losers
        // don't all retry at the exact same moment again), then try again.
        Interlocked.Increment(ref stats.Retries);
        await Task.Delay(Random.Shared.Next(5, 25) * attempt);
    }

    Interlocked.Increment(ref stats.GaveUp);
    return false;
}

// -----------------------------------------------------------------------------
// C) PESSIMISTIC: lock the row first ("FOR UPDATE"), then read, decide and write
//    inside one transaction. Other buyers WAIT at the SELECT until we commit, so
//    they always see the latest count. Simple and correct, but buyers queue up.
// -----------------------------------------------------------------------------
async Task<bool> PessimisticBuyAsync(NpgsqlConnection connection, BuyStats stats)
{
    await using var transaction = await connection.BeginTransactionAsync();

    await using var select = new NpgsqlCommand(
        "SELECT sold, capacity FROM seats WHERE id = 1 FOR UPDATE", connection, transaction);
    int sold, capacity;
    await using (var reader = await select.ExecuteReaderAsync())
    {
        await reader.ReadAsync();
        sold = reader.GetInt32(0);
        capacity = reader.GetInt32(1);
    }

    if (sold >= capacity)
    {
        await transaction.RollbackAsync();
        return false;
    }

    await SimulateWorkAsync(); // while we wait here, everyone else is blocked on the lock

    await using var update = new NpgsqlCommand("UPDATE seats SET sold = @sold WHERE id = 1", connection, transaction);
    update.Parameters.AddWithValue("sold", sold + 1); // safe: nobody could change it while we hold the lock
    await update.ExecuteNonQueryAsync();

    await transaction.CommitAsync(); // releases the lock
    return true;
}

// -----------------------------------------------------------------------------
// D) ATOMIC: let the database do the check and the write in ONE statement.
//    Postgres runs each UPDATE on the latest row version, so "sold < capacity"
//    is re-checked for every buyer. 1 row changed = got a seat, 0 = sold out.
// -----------------------------------------------------------------------------
async Task<bool> AtomicBuyAsync(NpgsqlConnection connection, BuyStats stats)
{
    await SimulateWorkAsync(); // same "work" as the others, but it can't break correctness here

    await using var update = new NpgsqlCommand(
        "UPDATE seats SET sold = sold + 1 WHERE id = 1 AND sold < capacity", connection);
    return await update.ExecuteNonQueryAsync() == 1;
}

// -----------------------------------------------------------------------------
// Helpers
// -----------------------------------------------------------------------------

static Task SimulateWorkAsync() => Task.Delay(Random.Shared.Next(5, 20));

static async Task<(int Sold, int Capacity, uint Version)> ReadSeatAsync(NpgsqlConnection connection)
{
    await using var select = new NpgsqlCommand("SELECT sold, capacity, xmin FROM seats WHERE id = 1", connection);
    await using var reader = await select.ExecuteReaderAsync();
    await reader.ReadAsync();
    return (reader.GetInt32(0), reader.GetInt32(1), reader.GetFieldValue<uint>(2));
}

async Task ResetSeatsAsync()
{
    await using var connection = new NpgsqlConnection(connectionString);
    await connection.OpenAsync();
    await using var command = new NpgsqlCommand(
        """
        DROP TABLE IF EXISTS seats;
        CREATE TABLE seats (id int PRIMARY KEY, capacity int NOT NULL, sold int NOT NULL);
        INSERT INTO seats (id, capacity, sold) VALUES (1, @capacity, 0);
        """, connection);
    command.Parameters.AddWithValue("capacity", Capacity);
    await command.ExecuteNonQueryAsync();
}

async Task<int> ReadSoldAsync()
{
    await using var connection = new NpgsqlConnection(connectionString);
    await connection.OpenAsync();
    await using var command = new NpgsqlCommand("SELECT sold FROM seats WHERE id = 1", connection);
    return (int)(await command.ExecuteScalarAsync())!;
}

static async Task EnsureDemoDatabaseAsync(NpgsqlConnectionStringBuilder builder)
{
    // Connect to the default "postgres" database to create ours if needed.
    var admin = new NpgsqlConnectionStringBuilder(builder.ConnectionString) { Database = "postgres" };
    await using var connection = new NpgsqlConnection(admin.ConnectionString);
    await connection.OpenAsync();

    await using var exists = new NpgsqlCommand("SELECT 1 FROM pg_database WHERE datname = @name", connection);
    exists.Parameters.AddWithValue("name", DemoDatabase);
    if (await exists.ExecuteScalarAsync() is null)
    {
        // Database names can't be parameters; DemoDatabase is a constant, so this is safe.
        await using var create = new NpgsqlCommand($"CREATE DATABASE {DemoDatabase}", connection);
        await create.ExecuteNonQueryAsync();
    }
}

static (string User, string Password) ReadCredentials()
{
    var user = Environment.GetEnvironmentVariable("POSTGRES_USER");
    var password = Environment.GetEnvironmentVariable("POSTGRES_PASSWORD");

    if (string.IsNullOrEmpty(user) || string.IsNullOrEmpty(password))
    {
        // Walk up from the current folder looking for the repo's .env file.
        var directory = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, ".env")))
        {
            directory = directory.Parent;
        }

        if (directory is not null)
        {
            foreach (var line in File.ReadAllLines(Path.Combine(directory.FullName, ".env")))
            {
                var parts = line.Split('=', 2);
                if (parts.Length != 2 || line.TrimStart().StartsWith('#'))
                {
                    continue;
                }
                if (parts[0].Trim() == "POSTGRES_USER") user ??= parts[1].Trim();
                if (parts[0].Trim() == "POSTGRES_PASSWORD") password ??= parts[1].Trim();
            }
        }
    }

    if (string.IsNullOrEmpty(user) || string.IsNullOrEmpty(password))
    {
        throw new InvalidOperationException(
            "Set POSTGRES_USER and POSTGRES_PASSWORD (or run from inside the repo so .env can be found).");
    }

    return (user, password);
}

/// <summary>Counters shared by all buyers in one scenario (updated with Interlocked = thread-safe).</summary>
internal sealed class BuyStats
{
    public int Retries;
    public int GaveUp;
    public int Errors;
}
