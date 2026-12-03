# Concurrency in TicketFlow: never sell the same seat twice

When a popular event opens, many people press **Buy** within the same second.
Each request runs in parallel on the server and talks to the same database row
(`ticket_types` → `Sold`, `Held`, `Capacity`). If the code is not written with
that in mind, two buyers can both see "1 seat left" and both get it.

The demo in [`samples/TicketFlow.RaceDemo`](../samples/TicketFlow.RaceDemo/Program.cs)
shows this with **50 parallel buyers and 5 seats**, using four techniques.

```powershell
docker compose up -d
dotnet run --project samples/TicketFlow.RaceDemo
```

## Demo output (captured 2026-12-01, local Docker Postgres 16)

```
Race demo: 50 buyers, 5 seats, each buyer wants 1 seat.
==============================================================================
A) Naive read-then-write
   buyers told 'success':  50   final sold in DB:   1   capacity: 5   => OVERSOLD
   retries: 0   gave up after max retries: 0   errors: 0   time: 91 ms
------------------------------------------------------------------------------
B) Optimistic (xmin check + retry)
   buyers told 'success':   5   final sold in DB:   5   capacity: 5   => OK
   retries: 132   gave up after max retries: 0   errors: 0   time: 202 ms
------------------------------------------------------------------------------
C) Pessimistic (SELECT ... FOR UPDATE)
   buyers told 'success':   5   final sold in DB:   5   capacity: 5   => OK
   retries: 0   gave up after max retries: 0   errors: 0   time: 177 ms
------------------------------------------------------------------------------
D) Atomic conditional UPDATE
   buyers told 'success':   5   final sold in DB:   5   capacity: 5   => OK
   retries: 0   gave up after max retries: 0   errors: 0   time: 66 ms
------------------------------------------------------------------------------
```

Scenario A is broken in **two** ways at once: all 50 buyers were told they got a
seat (oversold 10×), and the database only recorded 1 sale because every
`UPDATE sold = <old value + 1>` overwrote the others (**lost updates**).
Numbers vary from run to run; that is exactly what makes race conditions nasty.

## The four techniques

| | How it works | Pros | Cons | Pick it when |
|---|---|---|---|---|
| **A. Naive read-then-write** | `SELECT sold` → decide in C# → `UPDATE sold = @value` | Simple to write | **Wrong** under concurrency: oversells and loses updates | Never for shared counters |
| **B. Optimistic** | Read the row *and its version*; `UPDATE … WHERE xmin = @versionRead`; 0 rows → someone else won → re-read and retry | No locks held while the app "thinks"; works naturally with EF Core (`IsRowVersion`); scales well when conflicts are rare | Retries under heavy contention (132 here); needs a retry limit and a friendly "try again" message | Normal web apps with an ORM where most requests don't collide (**TicketFlow**) |
| **C. Pessimistic** | `BEGIN; SELECT … FOR UPDATE; …; COMMIT` locks the row until commit | Easy to reason about; no retries | Buyers queue behind the lock; a slow transaction blocks everyone; risk of deadlocks when locking several rows in different orders | Short critical sections with very high contention, or when a retry is expensive |
| **D. Atomic conditional UPDATE** | `UPDATE … SET sold = sold + 1 WHERE sold < capacity` and check "1 row affected" | Fastest, one round-trip, no retries, no locks held in app code | Only works when the whole rule fits in one SQL statement; bypasses the domain model (rules live in SQL, not C#) | Simple counters (likes, stock decrement) or as a raw-SQL hot path |

## Isolation levels in 60 seconds

The isolation level decides what a transaction can see of other transactions' work.

- **Read Committed**: PostgreSQL's **default**. Each statement sees data committed
  before *that statement* started. Two transactions can still read the same old
  value and both act on it, which is why scenario A breaks even inside transactions.
  But an `UPDATE` always works on the **latest committed** row version, which is why
  D is safe.
- **Repeatable Read**: the whole transaction sees one snapshot. If you try to update
  a row someone else changed after your snapshot, Postgres raises a serialization
  error and you must retry (similar in spirit to optimistic concurrency).
- **Serializable**: the strictest. Postgres guarantees the result is as if
  transactions ran one after another, aborting some with serialization errors.
  Correct but more retries and overhead.

TicketFlow keeps the default **Read Committed** and makes the risky update safe
explicitly (B), instead of raising the isolation level for every request.

## What TicketFlow uses and why

1. **Optimistic concurrency on `ticket_types` using Postgres `xmin`.**
   `TicketType.Version` is mapped with `.IsRowVersion()` (see
   `TicketTypeConfiguration`). Npgsql maps it to the hidden `xmin` system column,
   which changes on every update, so no extra column or trigger is needed.
   EF Core adds `WHERE xmin = @original` to every `UPDATE`; if another request got
   there first, EF throws `DbUpdateConcurrencyException`. `BookingService` catches
   it, clears the change tracker, reloads fresh data and retries (max 5 attempts,
   jittered backoff). The **rules stay in C#** (`TicketType.Hold` throws
   `SoldOutException`), which is the main reason to prefer B over D for us.
2. **A database CHECK constraint as the last line of defence:**
   `Sold >= 0 AND Held >= 0 AND Sold + Held <= Capacity` (`ck_ticket_types_counts`).
   Even if a future bug skipped the concurrency check, PostgreSQL would reject a row
   that oversells.
3. **Tests that prove it**: the Day 10 integration tests start a real Postgres in
   Docker (Testcontainers) and fire 50 parallel reservations at 5 seats, expecting
   exactly 5 to succeed.

## Update: under a big rush (k6 spike test)

The k6 spike test (500 buyers, 100 seats, [load-test.md](load-test.md)) showed that pure optimistic
retries never oversell but leave many buyers with "too busy, try again" while seats are left. A
reservation RETRY now locks the ticket_types rows with `SELECT ... FOR UPDATE` (in `Id` order) inside a
transaction, so losers queue instead of losing again. The first attempt stays lock-free.

