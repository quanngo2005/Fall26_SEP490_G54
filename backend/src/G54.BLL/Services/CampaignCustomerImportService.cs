using System.Text;
using System.Text.RegularExpressions;
using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Import;
using G54.BLL.Common.Import.Reading;
using G54.BLL.Common.Import.Template;
using G54.BLL.Dtos.DataImport;
using G54.BLL.Services.Import.CampaignCustomer;
using G54.DAL;
using G54.DAL.Entities;
using G54.DAL.Uow;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace G54.BLL.Services;

/// <summary>
/// Imports a campaign's customer list (CIF, name, phone, note): read -> map -> validate -> upsert in one
/// transaction (committing valid rows and skipping invalid ones). An existing customer, matched by CIF or by phone while it
/// has no CIF, updates name/phone/note only; the assignee and contact status are kept. Contract: docs/api/CAMPAIGN_CONTRACT.md §5.
/// </summary>
public sealed partial class CampaignCustomerImportService(
    IUnitOfWork uow,
    AppDbContext db,
    IExcelSheetReader reader,
    IOptions<SystemParametersOptions> parameters,
    CampaignAccess access) : ICampaignCustomerImportService
{
    private const string CifHeader = "Customer CIF";
    private const string NameHeader = "Tên khách hàng*";
    private const string PhoneHeader = "Số điện thoại";
    private const string NoteHeader = "Ghi chú";

    private static readonly ImportTemplate<CampaignCustomerRow> Template = new TemplateBuilder<CampaignCustomerRow>()
        .Column(CifHeader, (r, v) => r.CustomerCif = Upper(v), required: false)
        .Column(NameHeader, (r, v) => r.CustomerName = v)
        .Column(PhoneHeader, (r, v) => r.Phone = NormalizePhone(v), required: false)
        .Column(NoteHeader, (r, v) => r.Note = string.IsNullOrWhiteSpace(v) ? null : v, required: false)
        .Build();

    public byte[] GetTemplate() => TemplateWorkbookWriter.Write(Template);

    public async Task<ImportPreviewDto> PreviewAsync(
        Guid campaignId, string fileName, Stream file, Guid currentUserId, CancellationToken cancellationToken)
    {
        await EnsureCampaignIsOpenAsync(campaignId, cancellationToken);
        var rows = await AnalyzeAsync(campaignId, file, currentUserId, cancellationToken);

        var invalid = rows.Count(r => r.Errors.Count > 0);
        var create = rows.Count(r => r.Errors.Count == 0 && r.Existing is null);
        var update = rows.Count(r => r.Errors.Count == 0 && r.Existing is not null);

        return new ImportPreviewDto(
            fileName,
            new ImportSummaryDto(rows.Count, rows.Count - invalid, invalid, create, update),
            rows.Select(ToPreviewRow).ToList());
    }

    public async Task<ImportCommitResultDto> CommitAsync(
        Guid campaignId, Stream file, Guid currentUserId, CancellationToken cancellationToken)
    {
        await EnsureCampaignIsOpenAsync(campaignId, cancellationToken);
        var rows = await AnalyzeAsync(campaignId, file, currentUserId, cancellationToken);
        var validRows = rows.Where(r => r.Errors.Count == 0).ToList();
        if (validRows.Count == 0)
        {
            throw new BusinessRuleException(ErrorCodes.DataImportHasErrors, null, 422);
        }

        var skippedRows = rows
            .Where(r => r.Errors.Count > 0)
            .Select(r => new ImportSkippedRowDto(
                r.RowNumber,
                r.Errors.Select(e => new ImportErrorDto(e.Column, e.Code, e.Message)).ToList()))
            .ToList();

        try
        {
            return await uow.ExecuteInTransactionAsync(
                ct => WriteAsync(campaignId, validRows, skippedRows, currentUserId, ct),
                cancellationToken);
        }
        catch (Exception ex) when (PostgresConflict.IsUniqueViolation(ex))
        {
            // The unique index does not say which row collided, so the message is file-level.
            throw new ConflictException(
                "Mã CIF hoặc số điện thoại đã tồn tại trong chiến dịch. Không có dữ liệu nào được ghi.",
                ErrorCodes.DataImportConflict);
        }
    }

    // ---- read + validate -------------------------------------------------------------------------------

    private async Task EnsureCampaignIsOpenAsync(Guid campaignId, CancellationToken ct)
    {
        var campaign = await db.BusinessCampaigns.AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == campaignId, ct);
        CampaignCustomerService.EnsureCampaignOpen(campaign ?? throw new NotFoundException("Chiến dịch", campaignId));
    }

    private async Task<List<CampaignCustomerRow>> AnalyzeAsync(
        Guid campaignId, Stream file, Guid currentUserId, CancellationToken ct)
    {
        var sheet = reader.Read(file, parameters.Value.ImportMaxRows);
        var headerIndex = Template.BuildHeaderIndex(sheet.Headers);

        if (sheet.Rows.Count == 0)
        {
            throw new ValidationException("File không có dòng dữ liệu nào (chỉ có dòng tiêu đề hoặc để trống).");
        }

        var rows = sheet.Rows
            .Select(raw =>
            {
                var row = Template.MapRow(raw, headerIndex);
                row.RowNumber = raw.RowNumber;
                return row;
            })
            .ToList();

        Validate(rows);
        var validRows = rows.Where(r => r.Errors.Count == 0).ToList();
        await MatchExistingAsync(campaignId, validRows, ct);
        await WarnOnNameMismatchAsync(validRows.Where(r => r.CustomerCif is not null).ToList(), currentUserId, ct);
        await WarnOnOverlapAsync(campaignId, validRows, ct);
        return rows;
    }

    private async Task WarnOnOverlapAsync(Guid campaignId, List<CampaignCustomerRow> rows, CancellationToken ct)
    {
        var overlaps = await CampaignOverlap.LoadAsync(db, campaignId, rows.Select(r => r.CustomerCif), ct);
        foreach (var row in rows.Where(r => r.CustomerCif is not null))
        {
            if (overlaps.TryGetValue(row.CustomerCif!, out var campaigns))
            {
                row.Warnings.Add(new ImportError(CifHeader, ErrorCodes.CustomerInOtherCampaign,
                    $"Khách hàng đang có trong chiến dịch khác cùng sản phẩm: {string.Join(", ", campaigns)}. Dòng vẫn được nhập."));
            }
        }
    }

    // KPI-CALC CA-06: the shared Customer keeps its canonical name; a really different name in the file is reported.
    // Only Customers the caller can already see are compared: credited to an RM of a department the caller manages
    // (CIF event, no Lead needed) or linked to a Lead in a campaign the caller manages. The warning never reveals a
    // Customer known only to another branch (CT16).
    private async Task WarnOnNameMismatchAsync(List<CampaignCustomerRow> rows, Guid currentUserId, CancellationToken ct)
    {
        var cifs = rows.Select(r => r.CustomerCif!).Distinct().ToList();
        if (cifs.Count == 0)
        {
            return;
        }

        var scope = await access.ResolveAsync(currentUserId, "manage", ct);
        var everything = scope.Level >= AccessScope.AllLevel;
        var departments = scope.DepartmentIds ?? [];
        var manageable = scope.Filter(db.BusinessCampaigns);
        var names = await db.Customers.AsNoTracking()
            .Where(c => c.Cif != null && cifs.Contains(c.Cif) && c.FullName != null
                && (everything
                    || (c.CreditedEmployeeId != null && departments.Contains(c.CreditedEmployee!.DepartmentId))
                    || db.CampaignCustomers.Any(l => l.CustomerId == c.Id && manageable.Any(m => m.Id == l.BusinessCampaignId))))
            .ToDictionaryAsync(c => c.Cif!, c => c.FullName!, ct);
        foreach (var row in rows)
        {
            if (names.TryGetValue(row.CustomerCif!, out var canonical) && ComparableName(canonical) != ComparableName(row.CustomerName!))
            {
                row.Warnings.Add(new ImportError(NameHeader, ErrorCodes.CustomerNameMismatch,
                    $"Tên '{row.CustomerName}' khác tên khách hàng đã lưu '{canonical}' của CIF này. Hệ thống giữ tên đã lưu; chiến dịch lưu tên trong file."));
            }
        }
    }

    // Same name when only spacing, letter case or Unicode composition differ.
    private static string ComparableName(string name) =>
        string.Join(' ', name.Normalize(NormalizationForm.FormC).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            .ToUpperInvariant();

    private static void Validate(List<CampaignCustomerRow> rows)
    {
        foreach (var row in rows)
        {
            if (row.CustomerCif is null && row.Phone is null)
            {
                row.AddError(CifHeader, ErrorCodes.RequiredField, "Thiếu cả CIF và số điện thoại. Cần ít nhất một trong hai.");
            }

            Require(row, NameHeader, row.CustomerName);

            if (row.CustomerCif is { Length: > 50 })
            {
                row.AddError(CifHeader, ErrorCodes.DataImportInvalidValue, $"'{CifHeader}' tối đa 50 ký tự.");
            }

            if (row.CustomerName is { Length: > 200 })
            {
                row.AddError(NameHeader, ErrorCodes.DataImportInvalidValue, $"'{NameHeader}' tối đa 200 ký tự.");
            }

            if (row.Phone is not null && !IsValidPhone(row.Phone))
            {
                row.AddError(PhoneHeader, ErrorCodes.DataImportInvalidValue, $"'{PhoneHeader}' không hợp lệ.");
            }

            if (row.Note is { Length: > 1000 })
            {
                row.AddError(NoteHeader, ErrorCodes.DataImportInvalidValue, $"'{NoteHeader}' tối đa 1000 ký tự.");
            }
        }

        // Duplicates within the file: keep the first occurrence and flag subsequent rows.
        FlagDuplicates(rows, CifHeader, "CIF", r => r.CustomerCif);
        FlagDuplicates(rows, PhoneHeader, "Số điện thoại", r => r.CustomerCif is null ? r.Phone : null);
    }

    private static void FlagDuplicates(List<CampaignCustomerRow> rows, string column, string label, Func<CampaignCustomerRow, string?> key)
    {
        foreach (var group in rows.Where(r => key(r) is not null).GroupBy(r => key(r)!, StringComparer.OrdinalIgnoreCase))
        {
            foreach (var row in group.Skip(1))
            {
                row.AddError(column, ErrorCodes.DataImportDuplicate, $"{label} '{group.Key}' trùng với dòng {group.First().RowNumber}.");
            }
        }
    }

    internal static bool IsValidPhone(string phone)
    {
        if (!PhoneCharacters().IsMatch(phone))
        {
            return false;
        }

        var digitCount = phone.Count(char.IsDigit);
        return digitCount is >= 9 and <= 15;
    }

    private static void Require(CampaignCustomerRow row, string column, string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            row.AddError(column, ErrorCodes.RequiredField, $"'{column}' là bắt buộc nhập.");
        }
    }

    internal static string? NormalizePhone(string? value)
    {
        var phone = string.Concat((value ?? string.Empty).Where(ch => !char.IsWhiteSpace(ch)));
        return phone.Length == 0 ? null : phone.StartsWith("+84", StringComparison.Ordinal) ? $"0{phone[3..]}" : phone;
    }

    private static string? Upper(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim().ToUpperInvariant();

    private static ImportPreviewRowDto ToPreviewRow(CampaignCustomerRow r) => new(
        r.RowNumber,
        r.Errors.Count > 0 ? "INVALID" : r.Existing is not null ? "UPDATE" : "CREATE",
        new Dictionary<string, string?>
        {
            [CifHeader] = r.CustomerCif,
            [NameHeader] = r.CustomerName,
            [PhoneHeader] = r.Phone,
            [NoteHeader] = r.Note,
        },
        r.Errors.Select(e => new ImportErrorDto(e.Column, e.Code, e.Message)).ToList(),
        r.Warnings.Count == 0 ? null : r.Warnings.Select(e => new ImportErrorDto(e.Column, e.Code, e.Message)).ToList());

    // ---- load existing data (one batch, no N+1) --------------------------------------------------------

    /// <summary>
    /// Matches by CIF first, then by phone among the customers without a CIF. Rows without a CIF are matched first: a phone match
    /// is their only identity, and each customer is matched by phone once.
    /// </summary>
    private async Task MatchExistingAsync(Guid campaignId, List<CampaignCustomerRow> rows, CancellationToken ct)
    {
        var cifs = rows.Select(r => r.CustomerCif).OfType<string>().ToList();
        var phones = rows.Select(r => r.Phone).OfType<string>().ToList();

        // Tracked on purpose: upserts mutate these entities (WriteAsync updates them directly).
        var existing = await db.CampaignCustomers
            .Include(c => c.Work)
            .Where(c => c.BusinessCampaignId == campaignId
                && (c.CustomerCif == null ? phones.Contains(c.Phone!) : cifs.Contains(c.CustomerCif)))
            .ToListAsync(ct);
        var byCif = existing.Where(c => c.CustomerCif is not null).ToDictionary(c => c.CustomerCif!, StringComparer.OrdinalIgnoreCase);
        var byPhone = existing.Where(c => c.CustomerCif is null).ToDictionary(c => c.Phone!);

        foreach (var row in rows.OrderBy(r => r.CustomerCif is not null))
        {
            if (row.CustomerCif is not null && byCif.TryGetValue(row.CustomerCif, out var customer))
            {
                row.Existing = customer;
            }
            else if (row.Phone is not null && byPhone.Remove(row.Phone, out customer))
            {
                row.Existing = customer;
            }
        }
    }

    // ---- write -----------------------------------------------------------------------------------------

    private async Task<ImportCommitResultDto> WriteAsync(
        Guid campaignId,
        List<CampaignCustomerRow> rows,
        List<ImportSkippedRowDto> skippedRows,
        Guid currentUserId,
        CancellationToken ct)
    {
        var created = 0;
        var updated = 0;

        // Loaded lazily: only needed once a row updates an existing, open, Work-carrying customer.
        BusinessCampaign? campaign = null;
        WorkType? campaignWorkType = null;

        // KPI-CALC P3D-07: resolve shared identities only inside commit, never during preview.
        var identities = await CustomerKpiCreditService.ResolveCustomersAsync(db, rows
            .Where(r => r.CustomerCif is not null && (r.Existing is null
                || (r.Existing.CustomerCif is not null && !CampaignCustomerService.IsFinal(r.Existing.ContactStatus))))
            .ToDictionary(r => r.CustomerCif!, r => (string?)r.CustomerName), ct);
        var byPhone = await CustomerKpiCreditService.ResolvePhonesAsync(db, rows
            .Where(r => r.CustomerCif is null && (r.Existing is null || !CampaignCustomerService.IsFinal(r.Existing.ContactStatus)))
            .ToDictionary(r => r.Phone!, r => (string?)r.CustomerName), ct);

        foreach (var row in rows)
        {
            var identity = row.CustomerCif is null ? byPhone.GetValueOrDefault(row.Phone!) : identities.GetValueOrDefault(row.CustomerCif);
            if (row.Existing is { } customer)
            {
                // CLOSED and LOST are terminal: the row and its Work are never touched by a re-import.
                if (CampaignCustomerService.IsFinal(customer.ContactStatus))
                {
                    continue;
                }

                // Known by phone so far: the contacts already recorded go with the customer.
                identity ??= await CustomerIdentity.AssignCifAsync(db, customer.CustomerId, row.CustomerCif!, row.CustomerName, ct);
                identity.Phone ??= row.Phone;

                // Update only: assignee and contact status are kept.
                customer.CustomerId = identity.Id;
                customer.CustomerCif = row.CustomerCif;
                customer.CustomerName = row.CustomerName!;
                customer.Phone = row.Phone;
                customer.Note = row.Note;
                customer.UpdatedAt = DateTimeOffset.UtcNow;
                customer.UpdatedBy = currentUserId;
                updated++;

                if (customer.Work is { } work)
                {
                    (campaign, campaignWorkType) = await LoadCampaignAndWorkTypeAsync(campaignId, campaign, campaignWorkType, ct);
                    work.CustomerId = customer.CustomerId;
                    work.CustomerCif = customer.CustomerCif;
                    work.CustomerPhone = customer.Phone;
                    work.CustomerName = customer.CustomerName;
                    work.Title = $"[Chiến dịch {campaign.Code}] {customer.CustomerName}";
                    work.Description = campaignWorkType is null
                        ? work.Description
                        : CampaignLeadWork.Description(campaign, customer, campaignWorkType, null);
                    work.UpdatedAt = customer.UpdatedAt;
                }

                continue;
            }

            identity!.Phone ??= row.Phone;
            customer = new G54.DAL.Entities.CampaignCustomer
            {
                Id = Guid.NewGuid(),
                BusinessCampaignId = campaignId,
                CustomerId = identity.Id,
                CustomerCif = row.CustomerCif,
                CustomerName = row.CustomerName!,
                Phone = row.Phone,
                Note = row.Note,
                UpdatedAt = DateTimeOffset.UtcNow,
                UpdatedBy = currentUserId,
            };
            db.CampaignCustomers.Add(customer);
            created++;
        }

        await db.SaveChangesAsync(ct);
        var warnings = rows.Where(r => r.Warnings.Count > 0)
            .Select(r => new ImportRowWarningsDto(r.RowNumber, r.Warnings.Select(e => new ImportErrorDto(e.Column, e.Code, e.Message)).ToList()))
            .ToList();
        return new ImportCommitResultDto(created, updated, skippedRows.Count, [], skippedRows, warnings.Count == 0 ? null : warnings);
    }

    private async Task<(BusinessCampaign Campaign, WorkType? WorkType)> LoadCampaignAndWorkTypeAsync(
        Guid campaignId, BusinessCampaign? campaign, WorkType? campaignWorkType, CancellationToken ct)
    {
        if (campaign is not null)
        {
            return (campaign, campaignWorkType);
        }

        campaign = await db.BusinessCampaigns.FirstAsync(c => c.Id == campaignId, ct);
        campaignWorkType = await db.CampaignWorkTypes.AsNoTracking()
            .Where(cwt => cwt.BusinessCampaignId == campaignId)
            .Select(cwt => cwt.WorkType)
            .FirstOrDefaultAsync(ct);
        return (campaign, campaignWorkType);
    }

    [GeneratedRegex(@"^[0-9+ ]+$")]
    private static partial Regex PhoneCharacters();
}
