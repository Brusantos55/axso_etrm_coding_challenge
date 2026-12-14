# IntradayReport

A .NET 10 service that, every X minutes, writes a CSV with the aggregated hourly power position (Europe/London wall-clock time) built from `PowerService.dll`, the trading-system library supplied with the challenge.

> The original challenge statement (requirements and numeric example) was renamed to [`Instructions.md`](Instructions.md). This README documents the finished solution and every decision the statement left open.

## Quick start

```bash
dotnet build
dotnet test --filter "Category!=Integration"   # fast tests, never touch the real DLL
dotnet test --filter "Category=Integration"    # optional: real DLL (intermittent failures by design)

dotnet run --project src/IntradayReport.Worker -- --interval-minutes 10 --output-folder ./output
```

Parameters come from the CLI or `appsettings.json` (CLI wins):

| CLI | Configuration | Description |
|---|---|---|
| `--interval-minutes N` | `Extract:IntervalMinutes` | Minutes between extracts (1–1440) |
| `--output-folder PATH` | `Extract:OutputFolder` | Output folder; a relative path is resolved against the executable's folder |
| — | `Extract:MaxAttempts` | Attempts per call to the trading service (default 5) |

Only the `--flag value` form is accepted. `--flag=value` or a flag without a value **fails at startup** instead of silently falling back to configuration, because that fallback would hide operator mistakes.

## Layout

```
src/
  IntradayReport.Core/      Aggregation, CSV, retries, options, composition root
  IntradayReport.Worker/    Host (BackgroundService + Serilog) and scheduling
  IntradayReport.Console/   Console host
tests/IntradayReport.Tests/ xUnit + Moq
libs/netstandard2.0/        PowerService.dll
```

`IntradayReportComposition` is the **only** place that instantiates `Axpo.PowerService`. Everything else depends on `ITradeService`.

## Requirements coverage

| # | Requirement | Implementation |
|---|---|---|
| 1 | Modern .NET | .NET 10, C#, Generic Host |
| 2 | Hourly aggregation in London local time | `PowerPositionAggregator` works in UTC and converts to Europe/London, so DST is handled by the time-zone database |
| 3 | CSV `Local Time,Volume` with header | `CsvWriter`, `HH:mm` (see [qualifier decision](#qualifier-on-the-october-clock-change)) |
| 4 | `PowerPosition_YYYYMMDD_HHMM.csv`, local time | Extract time comes from a `TimeProvider` pinned to Europe/London |
| 5 | Folder from CLI or config | `ExtractOptions` |
| 6 | Extract every X minutes | `PeriodicTimer` in `Worker`; a tick never waits for the previous extract |
| 7 | No missed extract | Each scheduled extract retries until it succeeds, within a [bounded backlog](#known-limitations) |
| 8 | Extract at startup | The first cycle runs before waiting for the first tick |
| 9 | Production-grade logging | Serilog (console + daily rolling file), per-extract correlation |

## Decisions the statement left open

### Which day is queried
The power day starts at 23:00 on the previous calendar day. The code computes `electricDay = (local time + 1h).Date` and queries `electricDay + 1` (true *day-ahead*):

- Extract on 10/10 at 14:00 → electric day 10/10 → queries 11/10.
- Extract on 10/10 at 23:15 → already electric day 11/10 → queries 12/10.

The statement does not pin down this boundary. It is an explicit interpretation, covered by tests before and after 23:00.

### Volume type: `decimal`, 6 digits
The DLL returns `double`. Binary floating point cannot represent most decimal fractions exactly, and summing many `double` values accumulates representation error, which is unacceptable in a financial/trading report. The solution therefore:

1. Converts each period volume to `decimal` and rounds it to **6 decimal places** (`MidpointRounding.AwayFromZero`) *before* summing.
2. Sums in `decimal`, which is exact for decimal fractions, so the result does not depend on the order of the trades.
3. Writes up to 6 decimals with `CultureInfo.InvariantCulture` and no trailing zeros (`100`, `100.5`, `100.123456`), so the decimal separator never depends on the server's locale.

6 decimals means a resolution of one millionth of the volume unit. The author considers this ample for the power market; it is an engineering judgement, not a figure taken from the statement. Rounding to an integer was rejected because it would silently shift the traders' position by up to 0.5 units per period. Note that `Convert.ToDecimal(double)` keeps at most 15 significant digits, which still covers volumes up to ~10⁹ with 6 decimals.

### Qualifier on the October clock change
On the last Sunday of October, local `01:00` happens twice (BST and GMT) and the day has 25 periods. With plain `HH:mm` the CSV would contain two indistinguishable `01:00` rows, and a trader or downstream process could not tell which instant each volume belongs to. The two rows are therefore emitted as `01:00 A` and `01:00 B`, in chronological order.

**This is a deliberate deviation from requirement 3** (`HH:MM`), limited to 25-hour days. If a downstream consumer required strict `HH:MM`, removing the qualifier in `CsvWriter` is enough: row order already carries the information. In March (23 periods) the `01:00` row is simply absent.

### Other implementation details
- **Invalid data is rejected, not published.** No trades, trades without periods, or a period number outside the day's range (`1..23/24/25`) abort the extract with a clear message instead of publishing a partial or empty CSV. The worker then retries. Trades whose number of periods differs from the day's row count produce a warning.
- **Atomic write:** the CSV is written to a `.tmp` file in the same folder and moved into place, so a reader never sees a half-written file.
- **Name collisions:** if `PowerPosition_YYYYMMDD_HHMM.csv` already exists (the repeated hour of the October change, or a restart within the same minute), `_1`, `_2`… is appended instead of overwriting. This is a small, intentional deviation from the file-name pattern, preferred to losing data.
- **File-name time:** it is the *scheduled* time of the extract, not the time of the last retry, so it identifies the cycle.
- **UTF-8 without BOM**, system line endings.
- **Two retry layers:**
  - `TradeService`: exponential backoff (1, 2, 4… s, capped at 30 s), 30 s timeout per attempt, `MaxAttempts` configurable. It retries only `PowerServiceException` and `TimeoutException`.
  - `Worker`: if an extract still fails, it is retried every 10 s until it succeeds.
- **Fixed time zone:** `ZonedTimeProvider` forces Europe/London as the local zone regardless of the server's zone.

## Logging

Serilog writes to the console and to `logs/intradayreport-.log` (daily rolling) next to the executable. Levels are controlled from the `Serilog:MinimumLevel` section of `appsettings.json` (the default `Logging` section is not used). Timestamps use the host's local time with its offset; file names always use London time.

What is logged for production support:

- **Correlation:** every log line of a scheduled extract, retries and errors included, carries the same `ExtractId` and `ScheduledAt`, so one filter reconstructs the whole story of a cycle. Concurrent extracts interleave in the file; separate them by `ExtractId` (this is why attempt numbers may appear as 1, 3, 2, 4).
- **Retries:** each failed `PowerService` call logs attempt `n/N`, the exception and the wait before the next try.
- **Rejected data:** aggregation failures (no trades, no periods, out-of-range period) are logged with the reason, as are trades whose period count differs from the day's rows.
- **Backlog:** a warning when a tick is skipped because the maximum number of pending extracts is reached, and one warning per extract abandoned at shutdown.
- **Startup:** output folder, interval, time zone and `MaxAttempts`.
- **Configuration and fatal errors** are written to the log file as well as to the console.
- **Success:** trade count, row count and CSV path.

## SOLID

| Principle | Where |
|---|---|
| **S**RP | `TradeService` (fetch and retry), `PowerPositionAggregator` (aggregate), `CsvWriter` (serialize and write), `PowerPositionExtractor` (orchestrate one cycle), `Worker` (schedule), `ExtractOptions` (configuration) |
| **O**CP | A new output format or data source is added by implementing `ICsvWriter` / `ITradeService`, without touching the rest |
| **L**SP | Mocks and real implementations of `ITradeService` and `ICsvWriter` are interchangeable in the extractor |
| **I**SP | Minimal single-method interfaces |
| **D**IP | The core depends on `ITradeService`, `ICsvWriter`, `TimeProvider` and `ILogger<T>`; the concrete DLL is created only in the composition root |

## TDD

The tests (xUnit + Moq) are the executable specification:

- **Aggregator:** the statement's example, a normal day (24), spring (23, no 01:00) and autumn (25, two labelled 01:00).
- **Extractor:** the 23:00 boundary and failure propagation without writing a CSV.
- **TradeService:** retry after two `PowerServiceException`, attempts exhausted, timeout, use of the async API.
- **CsvWriter:** header, `HH:mm` format, file name, collisions, volume formatting up to 6 decimals, no leftover temp files.
- **ExtractOptions:** CLI over config, invalid flags, out-of-range interval.
- **Integration** (tagged `Integration`): the real DLL returns 25 and 23 periods on the clock-change days.

Tests are deterministic: time is injected, there is no network, and the real DLL is isolated in its own category. The retry delay is an injected `Func<TimeSpan, Task>` so backoff can be tested without waiting. `Worker` (backlog cap, shutdown behaviour) has no automated tests yet.

## Why this design works well with AI assistance

The project was built with AI assistants, and the architecture is what makes that reliable:

1. **Small, bounded context.** Single-responsibility classes mean one or two files are enough for an assistant to reason precisely; it does not need to "understand the whole repo".
2. **Tests are the contract.** A requested change is verified with `dotnet test`: AI output is accepted on evidence, not on trust.
3. **Injected dependencies make generated code testable.** `TimeProvider`, `ITradeService` and `ICsvWriter` are replaceable, so an assistant can propose tests with mocks without touching infrastructure.
4. **Assisted review.** A checklist-driven review prompt (README compliance, DST, retries, determinism) audited the code and surfaced real inconsistencies such as stale comments and documentation that contradicted the implemented behaviour.
5. **Localized changes.** Improvements such as the logging work touch a handful of files with low regression risk, and the test suite confirms it.

**Honest limit:** AI does not settle ambiguous requirements. The 23:00 boundary, the qualifier, and decimal-with-6-digits were decided by a person and documented here on purpose; otherwise an assistant (or a colleague) would pick whatever is most convenient.

## Known limitations

- **Bounded backlog (max 3 pending extracts).** If a tick arrives while 3 extracts are still retrying, that tick is skipped with a warning. During a long outage some scheduled extracts are therefore **lost** (requirement 7 is relaxed on purpose), in exchange for bounded resource use instead of unbounded tasks and load on the trading service.
- **No persistence across restarts:** extracts scheduled while the process is down are not recovered at startup.
- **Cooperative timeout:** the 30 s timeout stops waiting but does not cancel the DLL's internal call.
- **Late retries:** a retried extract is named with its scheduled time but contains data fetched later.