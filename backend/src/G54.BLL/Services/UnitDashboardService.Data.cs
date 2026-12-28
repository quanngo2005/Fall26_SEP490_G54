using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Extensions;
using G54.BLL.Dtos.UnitDashboard;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Services;

public sealed partial class UnitDashboardService
{
    private async Task<UnitData> LoadAsync(
        DepartmentHierarchy hierarchy, DepartmentNode unit, PeriodView view, DateOnly today, CancellationToken ct)
    {
        var subtree = hierarchy.Subtree(unit.Id);
        var definitions = await db.KpiDefinitions.AsNoTracking()
            .Where(k => k.Status == KpiStatus.Active || k.Status == KpiStatus.Inactive || k.Status == KpiStatus.Archived)
            .ToListAsync(ct);
        definitions.RemoveAll(k => !KpiWithdrawal.IsJudgedIn(k, view.End, today > view.End));
        var kpiIds = definitions.Select(k => k.Id).ToList();
        var rows = await LoadRowsAsync(definitions, subtree, view.Start, view.End, ct);
        var rowPeople = rows.Where(r => r.EmployeeId.HasValue).Select(r => r.EmployeeId!.Value).Distinct().ToList();
        var isBranch = unit.Level == DepartmentLevelType.Branch;
        var members = EmployeeDepartmentTimeline.MembersOf(db.EmployeeDepartmentHistories, subtree, view.Start, view.End);
        var people = await db.Employees.AsNoTracking()
            .Where(e => subtree.Contains(e.DepartmentId) || rowPeople.Contains(e.Id) || (!isBranch && members.Contains(e.Id)))
            .Select(e => new Person(e.Id, e.EmployeeCode, e.FullName, e.DepartmentId, e.JobPositionId, e.JobPosition.Code, e.Status))
            .ToListAsync(ct);
        var peopleIds = people.Select(p => p.Id).ToList();

        var childUnits = isBranch ? hierarchy.ChildrenOf(unit.Id).Select(id => hierarchy.Nodes[id]).Where(d => d.Status == RecordStatus.Active).ToList() : [];
        var ownerUnits = childUnits.Select(d => d.Id).Append(unit.Id).ToList();
        // A person's target counts in the unit they were in when the period began, so a later move leaves it there.
        var timeline = await EmployeeDepartmentTimeline.LoadAsync(db.EmployeeDepartmentHistories, isBranch ? [] : peopleIds, view.Start, view.End, ct);
        var ownerPeople = isBranch ? []
            : people.Where(p => subtree.Contains(timeline.FirstDepartment(p.Id) ?? p.DepartmentId)).Select(p => p.Id).ToList();
        var partIds = view.Parts.Select(p => p.Id).ToList();
        var yearStart = new DateOnly(view.Start.Year, 1, 1);
        var targets = (await db.TargetAssignments.AsNoTracking()
                .Where(t => t.Status == TargetAssignmentStatus.Active && kpiIds.Contains(t.KpiDefinitionId)
                    && (partIds.Contains(t.EvaluationPeriodId)
                        || (t.EvaluationPeriod.PeriodType == PeriodType.Year && t.EvaluationPeriod.StartDate == yearStart))
                    && ((t.EmployeeId != null && ownerPeople.Contains(t.EmployeeId.Value))
                        || (t.EmployeeId == null && t.DepartmentId != null && ownerUnits.Contains(t.DepartmentId.Value))))
                .Select(t => new { Owner = t.EmployeeId ?? t.DepartmentId!.Value, t.KpiDefinitionId, t.EvaluationPeriodId, t.TargetValue, t.CreatedAt, t.KpiDefinition.AggregationType })
                .ToListAsync(ct))
            .GroupBy(t => (t.Owner, t.KpiDefinitionId, t.EvaluationPeriodId)).ToDictionary(g => g.Key,
                g => EmployeeTargetRows.TargetOf(g.First().AggregationType, g, t => t.TargetValue, t => t.CreatedAt));
        var yearId = await db.EvaluationPeriods.AsNoTracking()
            .Where(p => p.PeriodType == PeriodType.Year && p.StartDate == yearStart).Select(p => (Guid?)p.Id).FirstOrDefaultAsync(ct);
        var plans = KpiMonthPlan.Build(await KpiMonthPlan.Query(db.TargetAssignments, view.Start, view.End)
            .Where(t => kpiIds.Contains(t.KpiDefinitionId)
                && ((t.EmployeeId != null && ownerPeople.Contains(t.EmployeeId.Value))
                    || (t.EmployeeId == null && t.DepartmentId != null && ownerUnits.Contains(t.DepartmentId.Value))))
            .ToListAsync(ct));

        var distinctIds = definitions.Where(KpiDistinctCustomerReader.Applies).Select(k => k.Id).ToHashSet();
        var cifs = await KpiDistinctCustomerReader.LoadAsync(db.WorkResultItems,
            rows.Where(r => distinctIds.Contains(r.KpiId)).Select(r => r.Row.ToDistinct()).ToList(), ct);
        var balances = today < view.Start ? new BalanceData([], [])
            : await LoadBalancesAsync(definitions, partIds, people, subtree, KpiBalanceSnapshotReader.ClosingDate(view.End, today), ct);

        var staff = people.Where(p => p.Status == EmployeeStatus.Active && p.PositionCode == JobPositionCodes.Sales && subtree.Contains(p.DepartmentId)).ToList();
        var workingDays = await workingCalendar.GetWorkingDaysAsync(null, view.Start, view.End, ct);
        var reference = profileReferences.Value.For(unit.Level.ToEnumString(), view.Start, view.End);
        var positions = await LoadPositionProfilesAsync(isBranch ? [] : people.Select(p => p.JobPositionId).Distinct().ToList(), view, ct);
        var data = new UnitData
        {
            Evaluator = new KpiProgressEvaluator(view.Start, view.End, today, workingDays, view.IsFinal, parameters.Value),
            RequiredThrough = KpiSourceMarks.RequiredThrough(workingDays, view.End, today),
            View = view,
            YearId = yearId,
            Hierarchy = hierarchy,
            Marks = await KpiSourceMarks.ConfirmedAsync(db.ImportBatches, ct),
            Rows = rows.ToLookup(r => r.KpiId),
            Cifs = cifs,
            Balances = balances,
            Targets = targets,
            Plans = plans,
            Reference = reference,
            ReferenceItems = reference is null ? [] : await LoadReferenceItemsAsync(reference, ct),
            PositionItems = positions,
            Unit = ToOwner(unit, subtree, staff),
            SalesStaffCount = staff.Count,
            PeopleIds = people.Where(p => p.Status == EmployeeStatus.Active && subtree.Contains(p.DepartmentId)).Select(p => p.Id).ToList(),
        };
        var withTarget = targets.Keys.Select(t => t.Owner).ToHashSet();
        var withRows = rowPeople.ToHashSet();
        data.Children = isBranch
            ? childUnits.Select(d => ToOwner(d, hierarchy.Subtree(d.Id), staff)).ToList()
            : people.Where(p => staff.Contains(p) || withRows.Contains(p.Id) || (withTarget.Contains(p.Id) && p.Status == EmployeeStatus.Active))
                .Select(p => new UnitOwner(p.Id, true, p.Code, p.Name, hierarchy.Nodes[p.DepartmentId].Name, [], [p.DepartmentId], p.JobPositionId))
                .ToList();

        var used = targets.Keys.Select(t => t.KpiDefinitionId).Concat(rows.Select(r => r.KpiId))
            .Concat(data.ReferenceItems.Where(i => i.KpiDefinitionId.HasValue).Select(i => i.KpiDefinitionId!.Value)).ToHashSet();
        var order = data.ReferenceItems.Where(i => i.KpiDefinitionId.HasValue).GroupBy(i => i.KpiDefinitionId!.Value)
            .ToDictionary(g => g.Key, g => g.Min(i => i.DisplayOrder));
        data.Kpis = definitions.Where(k => used.Contains(k.Id))
            .OrderBy(k => order.GetValueOrDefault(k.Id, int.MaxValue)).ThenBy(k => k.Code, StringComparer.Ordinal).ToList();
        data.UnitWeights = EvaluationProfileTree.ProfileWeights(data.ReferenceItems, view.End, data.NotApplicable(unit.Id));
        return data;

        static UnitOwner ToOwner(DepartmentNode node, List<Guid> departments, List<Person> staff)
        {
            var staffed = staff.Where(p => departments.Contains(p.DepartmentId)).Select(p => p.DepartmentId).Distinct().ToList();
            return new UnitOwner(node.Id, false, node.Code, node.Name, null, departments.ToHashSet(), staffed.Count > 0 ? staffed : [node.Id], null);
        }
    }

    /// <summary>
    /// The readings of the unit: what its people recorded while they were in it, plus the readings kept on a unit's own target
    /// because no person can be named. A reading is one ledger row, so moving it to a person never counts it twice (TC-X08).
    /// </summary>
    private async Task<List<UnitRow>> LoadRowsAsync(
        List<KpiDefinition> definitions, List<Guid> subtree, DateOnly start, DateOnly end, CancellationToken ct)
    {
        var kpis = definitions.Where(k => k.AggregationType != KpiAggregationType.Balance && !ServiceRatingKpi.ReadsRatings(k)).ToList();
        var kpiIds = kpis.Select(k => k.Id).ToList();
        var people = await EmployeeDepartmentTimeline.ReadActualsAsync(db.ActualProgresses, db.EmployeeDepartmentHistories, kpiIds,
            kpis.Where(k => EmployeeDepartmentTimeline.UsesHistory(k.AggregationType)).Select(k => k.Id).ToList(), subtree, start, end, ct);
        // Rating KPIs are read from the ratings, never from the ledger, as in the official score (P3D-08).
        people.AddRange(await EmployeeDepartmentTimeline.ReadRatingsAsync(db.ServiceRatings, db.EmployeeDepartmentHistories,
            definitions.Where(ServiceRatingKpi.ReadsRatings).ToList(), subtree, start, end, ct));
        var units = await db.ActualProgresses.AsNoTracking()
            .Where(a => a.Status == ActualProgressStatus.Valid && a.ProgressDate >= start && a.ProgressDate <= end
                && kpiIds.Contains(a.TargetAssignment.KpiDefinitionId) && a.TargetAssignment.EmployeeId == null
                && a.TargetAssignment.DepartmentId != null && subtree.Contains(a.TargetAssignment.DepartmentId.Value))
            .Select(a => new { a.Id, a.TargetAssignment.KpiDefinitionId, DepartmentId = a.TargetAssignment.DepartmentId!.Value, a.ProgressDate, a.Value, a.Denominator })
            .ToListAsync(ct);
        return people.Select(a => new UnitRow(a.KpiDefinitionId, a.EmployeeId, a.DepartmentId, a.Unattributed,
                new KpiProgressRow(a.Id, a.EmployeeId, a.Date, a.Value, a.Denominator)))
            .Concat(units.Select(a => new UnitRow(a.KpiDefinitionId, null, a.DepartmentId, false,
                new KpiProgressRow(a.Id, a.DepartmentId, a.ProgressDate, a.Value, a.Denominator))))
            .ToList();
    }

    /// <summary>The closing balances and who should have one: the people of the unit on that day who hold the KPI.</summary>
    private async Task<BalanceData> LoadBalancesAsync(
        List<KpiDefinition> definitions, List<Guid> partIds, List<Person> people, List<Guid> subtree, DateOnly closingDate, CancellationToken ct)
    {
        var kpiIds = definitions.Where(k => k.AggregationType == KpiAggregationType.Balance).Select(k => k.Id).ToList();
        if (kpiIds.Count == 0)
        {
            return new BalanceData([], []);
        }

        var then = await db.EmployeeDepartmentHistories.AsNoTracking()
            .Where(h => h.EffectiveFrom <= closingDate && (h.EffectiveTo == null || h.EffectiveTo > closingDate) && subtree.Contains(h.DepartmentId))
            .Select(h => new { h.EmployeeId, h.DepartmentId }).ToListAsync(ct);
        var departments = then.GroupBy(h => h.EmployeeId).ToDictionary(g => g.Key, g => g.First().DepartmentId);
        var candidates = people.Select(p => p.Id).Where(id => !departments.ContainsKey(id)).ToList();
        var dated = (await db.EmployeeDepartmentHistories.AsNoTracking().Where(h => candidates.Contains(h.EmployeeId))
            .Select(h => h.EmployeeId).ToListAsync(ct)).ToHashSet();
        foreach (var person in people.Where(p => !departments.ContainsKey(p.Id) && !dated.Contains(p.Id) && subtree.Contains(p.DepartmentId)))
        {
            departments[person.Id] = person.DepartmentId;
        }

        var ids = departments.Keys.ToList();
        var holders = await db.TargetAssignments.AsNoTracking()
            .Where(t => t.Status == TargetAssignmentStatus.Active && kpiIds.Contains(t.KpiDefinitionId) && partIds.Contains(t.EvaluationPeriodId)
                && t.EmployeeId != null && ids.Contains(t.EmployeeId.Value))
            .Select(t => new { EmployeeId = t.EmployeeId!.Value, t.KpiDefinitionId }).Distinct().ToListAsync(ct);
        var values = await KpiBalanceSnapshotReader.BalancesOnAsync(db.KpiBalanceSnapshots, kpiIds, closingDate, ct);
        return new BalanceData(values,
            holders.Select(h => (h.KpiDefinitionId, h.EmployeeId, departments[h.EmployeeId])).ToList());
    }

    private Task<List<EvaluationProfileItem>> LoadReferenceItemsAsync(UnitProfileReference reference, CancellationToken ct) =>
        db.EvaluationProfileItems.AsNoTracking().Include(i => i.KpiDefinition)
            .Where(i => i.EvaluationProfile.Code == reference.ProfileCode && i.EvaluationProfile.Version == reference.ProfileVersion
                && i.EvaluationProfile.ApprovedAt != null)
            .ToListAsync(ct);

    private async Task<Dictionary<Guid, ICollection<EvaluationProfileItem>>> LoadPositionProfilesAsync(
        List<Guid> positionIds, PeriodView view, CancellationToken ct)
    {
        var span = new EvaluationPeriod { StartDate = view.Start, EndDate = view.End };
        var profiles = positionIds.Count == 0 ? [] : await db.EvaluationProfiles.AsNoTracking()
            .Include(p => p.EvaluationProfileItems).ThenInclude(i => i.KpiDefinition)
            .Where(p => positionIds.Contains(p.JobPositionId)).UsableFor(span).ToListAsync(ct);
        return profiles.LatestByPosition().ToDictionary(p => p.Key, p => p.Value.EvaluationProfileItems);
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Globalization", "CA1311:Specify a culture or use an invariant version", Justification = "Translated to PostgreSQL upper().")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Globalization", "CA1304:Specify CultureInfo", Justification = "Npgsql translates only the parameterless ToUpper() to SQL upper().")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1862:Use StringComparison", Justification = "EF Core cannot translate string.Equals with StringComparison; upper() is translated to SQL.")]
    private async Task<UnitDashboardImportedFileDto?> LoadImportedFileAsync(List<Guid> peopleIds, CancellationToken ct)
    {
        var batch = await db.ImportBatches.AsNoTracking()
            .Where(b => b.FileType == ImportFileType.Transaction && b.Transactions.Any(t => peopleIds.Contains(t.EmployeeId)))
            .OrderByDescending(b => b.ImportedAt).ThenBy(b => b.Id)
            .Select(b => new { b.Id, b.FileName, b.ImportedAt, b.DataCompleteThrough, Rows = b.Transactions.Count(t => peopleIds.Contains(t.EmployeeId)) })
            .FirstOrDefaultAsync(ct);
        if (batch is null)
        {
            return null;
        }

        var claims = await db.WorkTransactions.AsNoTracking()
            .Where(w => w.Status != WorkTransactionStatus.InReview
                && db.ImportedTransactions.Any(t => t.ImportBatchId == batch.Id && peopleIds.Contains(t.EmployeeId)
                    && t.TransactionCode.ToUpper() == w.TransactionCode.ToUpper()))
            .GroupBy(w => w.Status).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, ct);
        var matched = claims.GetValueOrDefault(WorkTransactionStatus.Matched);
        var notMatched = claims.GetValueOrDefault(WorkTransactionStatus.NotMatched);
        return new UnitDashboardImportedFileDto(batch.Id, batch.FileName, batch.ImportedAt, batch.DataCompleteThrough,
            batch.Rows, matched, notMatched, batch.Rows - matched - notMatched,
            matched + notMatched == 0 ? null : Round(matched * 100m / (matched + notMatched)));
    }

    private sealed record Person(
        Guid Id, string Code, string Name, Guid DepartmentId, Guid JobPositionId, string PositionCode, EmployeeStatus Status);

    /// <param name="EmployeeId">Null when the reading sits on the unit's own target.</param>
    private sealed record UnitRow(Guid KpiId, Guid? EmployeeId, Guid DepartmentId, bool Unattributed, KpiProgressRow Row);

    private sealed record BalanceData(
        Dictionary<(Guid EmployeeId, Guid KpiId), decimal> Values, List<(Guid KpiId, Guid EmployeeId, Guid DepartmentId)> Holders);

    /// <summary>Whose progress is measured: the unit itself, a unit below it or a person.</summary>
    /// <param name="Departments">The unit with everything below it; empty for a person.</param>
    /// <param name="SourceUnits">The departments whose imported data must be complete.</param>
    private sealed record UnitOwner(
        Guid Id, bool IsPerson, string Code, string Name, string? UnitName, HashSet<Guid> Departments, List<Guid> SourceUnits, Guid? PositionId);

    /// <summary>Everything read for the viewed period; the figures are worked out by <see cref="KpiProgressEvaluator"/>.</summary>
    private sealed class UnitData
    {
        public required KpiProgressEvaluator Evaluator { get; init; }
        public required DateOnly RequiredThrough { get; init; }
        public required PeriodView View { get; init; }
        public required Guid? YearId { get; init; }
        public required DepartmentHierarchy Hierarchy { get; init; }
        public required IReadOnlyList<KpiUnitMark> Marks { get; init; }
        public required ILookup<Guid, UnitRow> Rows { get; init; }
        public required IReadOnlyDictionary<Guid, ProgressCifs> Cifs { get; init; }
        public required BalanceData Balances { get; init; }
        public required Dictionary<(Guid Owner, Guid KpiDefinitionId, Guid EvaluationPeriodId), decimal> Targets { get; init; }
        public required ILookup<(Guid Owner, Guid KpiId), KpiMonthPlan> Plans { get; init; }
        public required UnitProfileReference? Reference { get; init; }
        public required List<EvaluationProfileItem> ReferenceItems { get; init; }
        public required Dictionary<Guid, ICollection<EvaluationProfileItem>> PositionItems { get; init; }
        public required UnitOwner Unit { get; init; }
        public required int SalesStaffCount { get; init; }
        public required List<Guid> PeopleIds { get; init; }
        public List<UnitOwner> Children { get; set; } = [];
        public List<KpiDefinition> Kpis { get; set; } = [];
        public Dictionary<Guid, decimal> UnitWeights { get; set; } = [];

        /// <summary>
        /// The owner's own number for the period. A half year adds its two quarters for a volume and takes the last one otherwise;
        /// a threshold or balance without a number falls back to the year. A unit never borrows the total of its people.
        /// </summary>
        public decimal? TargetOf(KpiDefinition kpi, Guid owner)
        {
            decimal? At(Guid periodId) => Targets.TryGetValue((owner, kpi.Id, periodId), out var value) ? value : null;
            if (kpi.AggregationType != KpiAggregationType.Sum)
            {
                return At(View.Parts[^1].Id) ?? (YearId is Guid year ? At(year) : null);
            }

            var parts = View.Parts.Select(p => At(p.Id)).ToArray();
            return parts.Any(p => p is null) ? null : parts.Sum();
        }

        public KpiProgress Evaluate(KpiDefinition kpi, UnitOwner owner)
        {
            Func<DateOnly, KpiReading> read;
            if (kpi.AggregationType == KpiAggregationType.Balance)
            {
                var holders = Balances.Holders.Where(h => h.KpiId == kpi.Id
                    && (owner.IsPerson ? h.EmployeeId == owner.Id : owner.Departments.Contains(h.DepartmentId))).ToList();
                var found = holders.Where(h => Balances.Values.ContainsKey((h.EmployeeId, kpi.Id)))
                    .Select(h => Balances.Values[(h.EmployeeId, kpi.Id)]).ToList();
                var reading = new KpiReading(found.Count == 0 ? null : found.Sum(), found.Count > 0, IsPartial: found.Count < holders.Count);
                read = _ => reading;
            }
            else
            {
                var isClosed = View.Parts.All(p => p.Status == PeriodStatus.Closed);
                var rows = Rows[kpi.Id].Where(r => !r.Unattributed
                    && (owner.IsPerson ? r.EmployeeId == owner.Id : owner.Departments.Contains(r.DepartmentId))).Select(r => r.Row).ToList();
                read = lastDay => KpiProgressRow.Read(kpi, rows.Where(r => r.Date <= lastDay).ToList(), Cifs, isClosed);
            }

            return Evaluator.Evaluate(kpi, TargetOf(kpi, owner.Id), Plans[(owner.Id, kpi.Id)].ToList(),
                KpiSourceMarks.Of(Marks, Hierarchy, owner.SourceUnits), read);
        }

        /// <summary>KPIs given to the owner with a target that means "not applicable"; another owner's N/A never counts here (P6Z-03).</summary>
        public HashSet<Guid> NotApplicable(Guid owner) =>
            Kpis.Where(k => TargetOf(k, owner) is decimal target && !KpiRiskClassifier.IsTargetValid(k.Direction, target)).Select(k => k.Id).ToHashSet();

        public Dictionary<Guid, decimal> WeightsOf(UnitOwner owner) =>
            !owner.IsPerson ? EvaluationProfileTree.ProfileWeights(ReferenceItems, View.End, NotApplicable(owner.Id))
            : owner.PositionId is Guid position && PositionItems.TryGetValue(position, out var items)
                ? EvaluationProfileTree.ProfileWeights(items, View.End, NotApplicable(owner.Id)) : [];

        public decimal? UnassignedActual(KpiDefinition kpi)
        {
            var rows = Rows[kpi.Id].Where(r => r.EmployeeId is null).ToList();
            return rows.Count == 0 ? null : rows.Sum(r => r.Row.Value);
        }

        public int UnattributedCount(KpiDefinition kpi) => Rows[kpi.Id].Count(r => r.Unattributed);

        public UnitDashboardSourceDto[] Sources()
        {
            var units = Children.Any(c => !c.IsPerson)
                ? Children.Select(c => (c.Id, c.Name, c.SourceUnits))
                : Unit.SourceUnits.Select(id => (Id: id, Hierarchy.Nodes[id].Name, SourceUnits: new List<Guid> { id }));
            var marks = units.Select(u => (u.Id, u.Name, Marks: KpiSourceMarks.Of(Marks, Hierarchy, u.SourceUnits))).ToArray();
            var shared = KpiSourceMarks.Of(Marks, Hierarchy, Unit.SourceUnits);
            return [Source("CORE_BANKING", m => m.CoreBanking), Source("SERVICE_RATING", m => m.ServiceRating)];

            UnitDashboardSourceDto Source(string name, Func<KpiSourceMarks, DateOnly?> through) => new(name, through(shared), RequiredThrough,
                // Before the first working day has closed, the period needs nothing from the source yet.
                marks.Where(u => Evaluator.ClosedThrough is not null && (through(u.Marks) is not DateOnly day || day < RequiredThrough))
                    .Select(u => new UnitDashboardLateUnitDto(u.Id, u.Name, through(u.Marks))).ToArray());
        }
    }
}
