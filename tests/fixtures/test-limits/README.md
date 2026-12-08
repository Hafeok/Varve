# The test limits' fixtures

Cases for `eng/ci.cs`'s `test-limit-fixtures` job (#405). A gate that has
never failed is a gate nobody has tested (`docs/testing.md` §5).

Every test job in `eng/ci.cs` runs under a limit. Below it, a hang dump fires
when no test has ended for a set time. The job runs
`Varve.TestLimits.Fixture.Tests`, a test project made for it and run by
nothing else, under limits of seconds, through the same code as every test
job:

| Case | The project's tests | Limit | Hang dump | What must happen |
|---|---|---:|---:|---|
| stall | `Stall.SleepsPastTheLimit` sleeps for 10 minutes | 90 s | 20 s | the job fails before the limit; the failure names `Stall.SleepsPastTheLimit`; a `.dmp` is written; no test process is left |
| slow | ten `Slow.Crawl…` tests of 6 to 8 s each, run one after another | 30 s | 20 s | the job fails at the limit and says the run was slow, not stalled; it lists the slowest tests that had finished, with their times; no dump is written; no test process is left |

```
dotnet run eng/ci.cs -- --only test-limit-fixtures
```

The project is under `tests/fixtures/`, so it has no lockfile
(`Directory.Build.props`) and is not in `Varve.slnx`.
