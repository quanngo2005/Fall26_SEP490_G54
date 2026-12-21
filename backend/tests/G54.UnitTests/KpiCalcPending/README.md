# KPI calculation pending regressions

Set `G54_TEST_POSTGRES` to the dedicated test PostgreSQL admin connection. From the worktree root run:

```powershell
dotnet test backend/tests/G54.UnitTests -p:DefineConstants="KPI_CALC_PENDING" --filter "FullyQualifiedName~KpiCalcPending"
```

Remove each C# file's opening `#if KPI_CALC_PENDING` and closing `#endif` when its phase is ready.

- Phase 2 — `KpiCalcPendingBalanceTests.cs` and `KpiCalcPendingActualProgressTests.cs`
- Phase 3 — `KpiCalcPendingLoanTrancheTests.cs` and `KpiCalcPendingTransactionDateTests.cs`
