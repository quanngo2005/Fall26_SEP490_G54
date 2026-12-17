using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Models;
using G54.BLL.Dtos.Admin;
using G54.BLL.Services.Import.EmployeeOrganization;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Services;

public sealed partial class AdminAccountService(
    AppDbContext dbContext,
    IPasswordEncoder passwordEncoder,
    IAuthSessionStore sessionStore) : IAdminAccountService
{
    [GeneratedRegex("^[a-z0-9._@-]{3,50}$", RegexOptions.Compiled)]
    private static partial Regex UsernameRegex();

    [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$", RegexOptions.Compiled)]
    private static partial Regex EmailRegex();

    [GeneratedRegex(@"\d+$", RegexOptions.Compiled)]
    private static partial Regex TrailingDigitsRegex();

    private const string DefaultEmailDomain = "@bpms.com";

    public async Task<IReadOnlyList<RoleSummaryDto>> GetRolesAsync(CancellationToken cancellationToken = default)
    {
        var rows = await dbContext.Roles
            .AsNoTracking()
            .OrderBy(role => role.Name)
            .Select(role => new
            {
                role.Id,
                role.Code,
                role.Name,
                role.Description,
                AccountCount = role.UserRoles.Count,
                role.Status,
            })
            .ToListAsync(cancellationToken);

        return rows
            .Select(role => new RoleSummaryDto(
                role.Id,
                role.Code,
                role.Name,
                RoleCodes.All.Contains(role.Code, StringComparer.OrdinalIgnoreCase),
                role.Description,
                role.AccountCount,
                role.Status == RecordStatus.Active ? "Active" : "Inactive"))
            .ToList();
    }

    public async Task<PagedResult<UserAccountSummaryDto>> GetAccountsAsync(
        UserAccountFilterDto filter,
        CancellationToken cancellationToken = default)
    {
        var page = Math.Max(filter.Page, 1);
        var pageSize = Math.Clamp(filter.PageSize, 1, 100);
        var query = dbContext.Accounts
            .AsNoTracking()
            .Include(account => account.Employee)
                .ThenInclude(employee => employee.Department)
            .Include(account => account.Employee)
                .ThenInclude(employee => employee.JobPosition)
            .Include(account => account.UserRoles)
                .ThenInclude(userRole => userRole.Role)
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(filter.Keyword))
        {
            var pattern = LikePattern.Contains(filter.Keyword.Trim());
            query = query.Where(account =>
                EF.Functions.ILike(account.Username, pattern, LikePattern.Escape)
                || EF.Functions.ILike(account.Employee.EmployeeCode, pattern, LikePattern.Escape)
                || EF.Functions.ILike(account.Employee.FullName, pattern, LikePattern.Escape));
        }

        if (filter.RoleId.HasValue)
        {
            query = query.Where(account => account.UserRoles.Any(userRole => userRole.RoleId == filter.RoleId));
        }

        var hierarchy = await DepartmentHierarchy.LoadAsync(dbContext.Departments, cancellationToken);

        if (filter.BranchId.HasValue)
        {
            if (!hierarchy.Nodes.ContainsKey(filter.BranchId.Value))
            {
                return new PagedResult<UserAccountSummaryDto>([], 0, page, pageSize);
            }

            var branchSubtree = hierarchy.Subtree(filter.BranchId.Value);
            query = query.Where(account => branchSubtree.Contains(account.Employee.DepartmentId));
        }

        if (filter.DepartmentId.HasValue)
        {
            query = query.Where(account => account.Employee.DepartmentId == filter.DepartmentId);
        }

        if (!string.IsNullOrWhiteSpace(filter.Status))
        {
            query = filter.Status.ToUpperInvariant() switch
            {
                "LOCKED" => query.Where(account => account.IsLocked
                    && account.Employee.Status != EmployeeStatus.Terminated),
                "ACTIVE" => query.Where(account => !account.IsLocked
                    && account.Employee.Status == EmployeeStatus.Active),
                "EMPLOYEE_TERMINATED" => query.Where(account => account.Employee.Status == EmployeeStatus.Terminated),
                _ => query.Where(_ => false),
            };
        }

        var totalCount = await query.CountAsync(cancellationToken);
        var accounts = await query
            .OrderBy(account => account.Employee.EmployeeCode)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        var items = accounts.Select(account =>
        {
            var role = account.UserRoles
                .Select(userRole => userRole.Role)
                .OrderBy(candidate => candidate.Name)
                .FirstOrDefault();
            var (branchId, branchCode, branchName) = ResolveBranch(account.Employee.DepartmentId, hierarchy);
            return new UserAccountSummaryDto(
                account.Id,
                account.Username,
                account.Employee.EmployeeCode,
                account.Employee.FullName,
                account.Employee.Department.Code,
                account.Employee.Department.Name,
                account.Employee.JobPosition.Title,
                role?.Id ?? Guid.Empty,
                role?.Name ?? string.Empty,
                ResolveStatus(account),
                branchId,
                branchCode,
                branchName);
        }).ToList();

        return new PagedResult<UserAccountSummaryDto>(items, totalCount, page, pageSize);
    }

    public async Task<UserAccountSummaryCountsDto> GetSummaryAsync(CancellationToken cancellationToken = default)
    {
        var activeCount = await dbContext.Accounts
            .AsNoTracking()
            .CountAsync(account => !account.IsLocked && account.Employee.Status == EmployeeStatus.Active, cancellationToken);

        var lockedCount = await dbContext.Accounts
            .AsNoTracking()
            .CountAsync(account => account.IsLocked && account.Employee.Status != EmployeeStatus.Terminated, cancellationToken);

        var employeesWithoutAccountCount = await dbContext.Employees
            .AsNoTracking()
            .CountAsync(employee => employee.Status != EmployeeStatus.Terminated && employee.Account == null, cancellationToken);

        return new UserAccountSummaryCountsDto(activeCount, lockedCount, employeesWithoutAccountCount);
    }

    public async Task<IReadOnlyList<EligibleEmployeeDto>> GetEligibleEmployeesAsync(CancellationToken cancellationToken = default)
    {
        var rolesByCode = await dbContext.Roles
            .AsNoTracking()
            .Where(role => role.Status == RecordStatus.Active)
            .ToDictionaryAsync(role => role.Code, role => role.Id, StringComparer.OrdinalIgnoreCase, cancellationToken);

        var employees = await dbContext.Employees
            .AsNoTracking()
            .Include(employee => employee.Department)
            .Include(employee => employee.JobPosition)
            .Where(employee => employee.Status != EmployeeStatus.Terminated && employee.Account == null)
            .OrderBy(employee => employee.EmployeeCode)
            .ToListAsync(cancellationToken);

        var hierarchy = await DepartmentHierarchy.LoadAsync(dbContext.Departments, cancellationToken);

        return employees.Select(employee =>
        {
            var roleCode = PositionMapping.RoleCodeFor(employee.JobPosition.Code);
            Guid? suggestedRoleId = roleCode is not null && rolesByCode.TryGetValue(roleCode, out var rId) ? rId : null;
            var suggestedUsername = SuggestUsername(employee.Email, employee.EmployeeCode);
            var (branchId, branchCode, branchName) = ResolveBranch(employee.DepartmentId, hierarchy);
            return new EligibleEmployeeDto(
                employee.Id,
                employee.EmployeeCode,
                employee.FullName,
                employee.Department.Code,
                employee.Department.Name,
                employee.JobPosition.Title,
                employee.Email,
                "HRM Sync",
                suggestedRoleId,
                suggestedUsername,
                branchId,
                branchCode,
                branchName);
        }).ToList();
    }

    public async Task<AccountAvailabilityDto> CheckAvailabilityAsync(
        string? email,
        string? fullName,
        CancellationToken cancellationToken = default)
    {
        var rawEmail = (email ?? string.Empty).Trim().ToLowerInvariant();
        if (!string.IsNullOrWhiteSpace(rawEmail))
        {
            var normalized = rawEmail.Contains('@', StringComparison.Ordinal)
                ? rawEmail
                : $"{rawEmail}{DefaultEmailDomain}";
            var atIndex = normalized.IndexOf('@', StringComparison.Ordinal);
            var localPart = atIndex > 0 ? normalized[..atIndex] : normalized;
            var domain = atIndex > 0 ? normalized[atIndex..] : DefaultEmailDomain;
            var stem = TrailingDigitsRegex().Replace(localPart, string.Empty);
            if (string.IsNullOrWhiteSpace(stem))
            {
                stem = localPart;
            }

            var taken = await LoadTakenIdentifiersAsync(stem, domain, cancellationToken);
            var available = !taken.Contains(normalized) && !taken.Contains(localPart);
            var suggested = available ? normalized : PickNextAvailableEmail(stem, domain, taken);
            return new AccountAvailabilityDto(available, suggested);
        }

        var baseLocal = BaseEmailLocalPartFromName(fullName ?? string.Empty);
        if (string.IsNullOrWhiteSpace(baseLocal))
        {
            return new AccountAvailabilityDto(false, null);
        }

        var takenForName = await LoadTakenIdentifiersAsync(baseLocal, DefaultEmailDomain, cancellationToken);
        var suggestedForName = PickNextAvailableEmail(baseLocal, DefaultEmailDomain, takenForName);
        return new AccountAvailabilityDto(true, suggestedForName);
    }

    private async Task<HashSet<string>> LoadTakenIdentifiersAsync(
        string stem,
        string domain,
        CancellationToken cancellationToken)
    {
        var prefixPattern = LikePattern.Exact(stem) + "%";
        var usernames = await dbContext.Accounts
            .AsNoTracking()
            .Where(a => EF.Functions.ILike(a.Username, prefixPattern, LikePattern.Escape))
            .Select(a => a.Username)
            .ToListAsync(cancellationToken);

        var emails = await dbContext.Employees
            .AsNoTracking()
            .Where(e => EF.Functions.ILike(e.Email, prefixPattern, LikePattern.Escape))
            .Select(e => e.Email)
            .ToListAsync(cancellationToken);

        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in usernames.Concat(emails))
        {
            var lower = item.Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(lower))
            {
                continue;
            }

            taken.Add(lower);
            if (lower.EndsWith(domain, StringComparison.OrdinalIgnoreCase))
            {
                taken.Add(lower[..^domain.Length]);
            }
        }

        return taken;
    }

    private static string PickNextAvailableEmail(string stem, string domain, HashSet<string> taken)
    {
        var first = $"{stem}{domain}";
        if (!taken.Contains(first) && !taken.Contains(stem))
        {
            return first;
        }

        var suffix = 1;
        while (true)
        {
            var local = $"{stem}{suffix}";
            var candidate = $"{local}{domain}";
            if (!taken.Contains(candidate) && !taken.Contains(local))
            {
                return candidate;
            }

            suffix++;
        }
    }

    private static string BaseEmailLocalPartFromName(string fullName)
    {
        if (string.IsNullOrWhiteSpace(fullName))
        {
            return string.Empty;
        }

        var replaced = fullName.Replace('đ', 'd').Replace('Đ', 'd');
        var decomposed = replaced.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            var lower = char.ToLowerInvariant(c);
            sb.Append((lower is >= 'a' and <= 'z') || (lower is >= '0' and <= '9') ? lower : ' ');
        }

        var words = sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return words.Length switch
        {
            0 => string.Empty,
            1 => words[0],
            _ => $"{words[^1]}.{words[0]}",
        };
    }

    public async Task<UserAccountDetailDto> GetAccountDetailAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var account = await dbContext.Accounts
            .AsNoTracking()
            .Include(candidate => candidate.Employee)
                .ThenInclude(employee => employee.Department)
            .Include(candidate => candidate.Employee)
                .ThenInclude(employee => employee.JobPosition)
            .Include(candidate => candidate.UserRoles)
                .ThenInclude(userRole => userRole.Role)
            .SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken)
            ?? throw new NotFoundException("Tài khoản", id);

        var role = account.UserRoles
            .Select(userRole => userRole.Role)
            .OrderBy(candidate => candidate.Name)
            .FirstOrDefault();

        var suggestedRoleCode = PositionMapping.RoleCodeFor(account.Employee.JobPosition.Code);
        Guid? suggestedRoleId = null;
        if (suggestedRoleCode is not null)
        {
            suggestedRoleId = await dbContext.Roles
                .AsNoTracking()
                .Where(candidate => candidate.Code == suggestedRoleCode)
                .Select(candidate => (Guid?)candidate.Id)
                .FirstOrDefaultAsync(cancellationToken);
        }

        var idText = account.Id.ToString();
        var entityLogs = await dbContext.AuditLogs
            .AsNoTracking()
            .Where(log => log.EntityName == nameof(Account) && log.EntityId == idText)
            .OrderByDescending(log => log.OccurredAt)
            .Take(20)
            .ToListAsync(cancellationToken);

        var authLogs = await dbContext.AuthAuditLogs
            .AsNoTracking()
            .Where(log => log.ActorId == account.Id)
            .OrderByDescending(log => log.OccurredAt)
            .Take(20)
            .ToListAsync(cancellationToken);

        var createLog = entityLogs
            .Where(log => log.Action == "Create")
            .OrderBy(log => log.OccurredAt)
            .FirstOrDefault();

        var passwordChangeLog = entityLogs
            .Where(log => log.Action == "Update" && log.ChangedColumns != null && log.ChangedColumns.Contains("PasswordHash"))
            .OrderByDescending(log => log.OccurredAt)
            .FirstOrDefault();

        var history = entityLogs
            .Select(log => new UserAccountHistoryEntryDto(
                log.OccurredAt,
                FormatAuditEvent(log.Action, log.ChangedColumns),
                string.IsNullOrWhiteSpace(log.ActorName) ? "System" : log.ActorName))
            .Concat(authLogs.Select(log => new UserAccountHistoryEntryDto(
                log.OccurredAt,
                FormatAuthAction(log.Action),
                account.Username)))
            .OrderByDescending(entry => entry.OccurredAt)
            .Take(25)
            .ToList();

        var hierarchy = await DepartmentHierarchy.LoadAsync(dbContext.Departments, cancellationToken);
        var (branchId, branchCode, branchName) = ResolveBranch(account.Employee.DepartmentId, hierarchy);

        return new UserAccountDetailDto(
            account.Id,
            account.Username,
            account.Employee.EmployeeCode,
            account.Employee.FullName,
            account.Employee.Department.Code,
            account.Employee.JobPosition.Title,
            role?.Id ?? Guid.Empty,
            role?.Name ?? string.Empty,
            ResolveStatus(account),
            account.EmployeeId,
            account.Employee.Department.Name,
            suggestedRoleId,
            createLog?.OccurredAt ?? account.LastSyncAt,
            string.IsNullOrWhiteSpace(createLog?.ActorName) ? "System / HRM Sync" : createLog.ActorName,
            passwordChangeLog?.OccurredAt,
            history,
            branchId,
            branchCode,
            branchName);
    }

    public async Task<CreateUserAccountResultDto> CreateAccountAsync(
        CreateUserAccountRequestDto request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var username = (request.Username ?? string.Empty).Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(username) || !UsernameRegex().IsMatch(username))
        {
            throw new ValidationException("Tên đăng nhập phải từ 3–50 ký tự chữ thường, số hoặc dấu chấm, @, gạch ngang, gạch dưới.");
        }

        string? manualPassword = string.IsNullOrEmpty(request.InitialPassword) ? null : request.InitialPassword;
        if (manualPassword is not null && (manualPassword.Length < 8 || manualPassword.Length > 100))
        {
            throw new ValidationException("Mật khẩu ban đầu phải từ 8 đến 100 ký tự.");
        }

        var role = await dbContext.Roles
            .AsNoTracking()
            .SingleOrDefaultAsync(r => r.Id == request.RoleId && r.Status == RecordStatus.Active, cancellationToken)
            ?? throw new NotFoundException("Vai trò", request.RoleId);

        var exactPattern = LikePattern.Exact(username);
        var usernameTaken = await dbContext.Accounts
            .AsNoTracking()
            .AnyAsync(account => EF.Functions.ILike(account.Username, exactPattern, LikePattern.Escape), cancellationToken);
        if (usernameTaken)
        {
            throw new ConflictException(ErrorCodes.GetDefaultMessage(ErrorCodes.UsernameExists), ErrorCodes.UsernameExists);
        }

        var now = DateTimeOffset.UtcNow;
        var employee = await ResolveOrCreateEmployeeForAccountAsync(request, role.Code, now, cancellationToken);

        var temporaryPassword = manualPassword ?? TemporaryPassword.Generate();
        var account = new Account
        {
            Id = Guid.NewGuid(),
            EmployeeId = employee.Id,
            Username = username,
            PasswordHash = passwordEncoder.Encode(temporaryPassword),
            MustChangePassword = request.MustChangePassword,
            IsLocked = false,
            LastSyncAt = now,
            UpdatedAt = now,
        };

        dbContext.Accounts.Add(account);
        dbContext.UserRoles.Add(new UserRole
        {
            Id = Guid.NewGuid(),
            AccountId = account.Id,
            RoleId = request.RoleId,
        });

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (Exception ex) when (PostgresConflict.IsUniqueViolation(ex))
        {
            throw new ConflictException(ErrorCodes.GetDefaultMessage(ErrorCodes.UsernameExists), ErrorCodes.UsernameExists);
        }

        var detail = await GetAccountDetailAsync(account.Id, cancellationToken);
        return new CreateUserAccountResultDto(detail, temporaryPassword);
    }

    private async Task<Employee> ResolveOrCreateEmployeeForAccountAsync(
        CreateUserAccountRequestDto request,
        string roleCode,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (request.EmployeeId is { } employeeId && employeeId != Guid.Empty)
        {
            var existing = await dbContext.Employees
                .Include(candidate => candidate.Account)
                .SingleOrDefaultAsync(candidate => candidate.Id == employeeId, cancellationToken)
                ?? throw new NotFoundException("Nhân sự", employeeId);

            if (existing.Status == EmployeeStatus.Terminated)
            {
                throw new ValidationException("Không thể tạo tài khoản cho nhân sự đã nghỉ việc.");
            }

            if (existing.Account is not null)
            {
                throw new ConflictException(ErrorCodes.GetDefaultMessage(ErrorCodes.AccountExists), ErrorCodes.AccountExists);
            }

            return existing;
        }

        var employeeCode = (request.EmployeeCode ?? string.Empty).Trim();
        var fullName = (request.FullName ?? string.Empty).Trim();
        var email = (request.Email ?? string.Empty).Trim().ToLowerInvariant();

        if (employeeCode.Length > 50)
        {
            throw new ValidationException("Mã nhân viên tối đa 50 ký tự.");
        }

        if (string.IsNullOrWhiteSpace(fullName) || fullName.Length > 200)
        {
            throw new ValidationException("Họ tên nhân sự là bắt buộc và tối đa 200 ký tự.");
        }

        if (string.IsNullOrWhiteSpace(email) || email.Length > 255 || !EmailRegex().IsMatch(email))
        {
            throw new ValidationException("Email nhân sự không hợp lệ.");
        }

        var resolvedDepartmentId = request.DepartmentId is { } explicitDept && explicitDept != Guid.Empty
            ? explicitDept
            : (request.BranchId is { } fallbackBranch && fallbackBranch != Guid.Empty && roleCode.Equals(RoleCodes.BranchManager, StringComparison.OrdinalIgnoreCase)
                ? fallbackBranch
                : Guid.Empty);

        if (resolvedDepartmentId == Guid.Empty)
        {
            throw new ValidationException("Phòng ban là bắt buộc khi tạo tài khoản thủ công.");
        }

        var hierarchy = await DepartmentHierarchy.LoadAsync(dbContext.Departments, cancellationToken);
        if (!hierarchy.Nodes.TryGetValue(resolvedDepartmentId, out var deptNode) || deptNode.Status != RecordStatus.Active)
        {
            throw new NotFoundException("Phòng ban", resolvedDepartmentId);
        }

        if (request.BranchId is { } requestedBranchId && requestedBranchId != Guid.Empty)
        {
            if (!hierarchy.Nodes.TryGetValue(requestedBranchId, out var branchNode)
                || branchNode.Status != RecordStatus.Active
                || branchNode.Level != DepartmentLevelType.Branch)
            {
                throw new NotFoundException("Chi nhánh", requestedBranchId);
            }

            if (hierarchy.BranchRoot(resolvedDepartmentId) != requestedBranchId)
            {
                throw new ValidationException("Phòng ban đã chọn không thuộc chi nhánh tương ứng.");
            }
        }

        var departmentId = resolvedDepartmentId;

        Guid jobPositionId;
        if (request.JobPositionId is { } explicitPositionId && explicitPositionId != Guid.Empty)
        {
            var positionExists = await dbContext.JobPositions
                .AsNoTracking()
                .AnyAsync(pos => pos.Id == explicitPositionId && pos.Status == RecordStatus.Active, cancellationToken);
            if (!positionExists)
            {
                throw new NotFoundException("Vị trí công việc", explicitPositionId);
            }

            jobPositionId = explicitPositionId;
        }
        else
        {
            var defaultPosCode = PositionMapping.DefaultJobPositionCodeForRole(roleCode);
            var resolvedPositionId = defaultPosCode is not null
                ? await dbContext.JobPositions
                    .AsNoTracking()
                    .Where(pos => pos.Status == RecordStatus.Active && pos.Code == defaultPosCode)
                    .Select(pos => (Guid?)pos.Id)
                    .FirstOrDefaultAsync(cancellationToken)
                : null;
            resolvedPositionId ??= await dbContext.JobPositions
                .AsNoTracking()
                .Where(pos => pos.Status == RecordStatus.Active)
                .OrderBy(pos => pos.Code)
                .Select(pos => (Guid?)pos.Id)
                .FirstOrDefaultAsync(cancellationToken);
            jobPositionId = resolvedPositionId
                ?? throw new ValidationException("Chưa có vị trí công việc hoạt động để tạo hồ sơ nhân sự.");
        }

        if (string.IsNullOrWhiteSpace(employeeCode))
        {
            employeeCode = await GenerateNextEmployeeCodeAsync(cancellationToken);
        }
        else
        {
            var codePattern = LikePattern.Exact(employeeCode);
            if (await dbContext.Employees.AsNoTracking().AnyAsync(e => EF.Functions.ILike(e.EmployeeCode, codePattern, LikePattern.Escape), cancellationToken))
            {
                throw new ConflictException(ErrorCodes.GetDefaultMessage(ErrorCodes.EmployeeCodeExists), ErrorCodes.EmployeeCodeExists);
            }
        }

        var emailPattern = LikePattern.Exact(email);
        if (await dbContext.Employees.AsNoTracking().AnyAsync(e => EF.Functions.ILike(e.Email, emailPattern, LikePattern.Escape), cancellationToken))
        {
            throw new ConflictException(ErrorCodes.GetDefaultMessage(ErrorCodes.EmailExists), ErrorCodes.EmailExists);
        }

        var created = new Employee
        {
            Id = Guid.NewGuid(),
            EmployeeCode = employeeCode,
            FullName = fullName,
            Email = email,
            DepartmentId = departmentId,
            JobPositionId = jobPositionId,
            Status = EmployeeStatus.Active,
            LastSyncAt = now,
            UpdatedAt = now,
        };
        dbContext.Employees.Add(created);
        return created;
    }

    private async Task<string> GenerateNextEmployeeCodeAsync(CancellationToken cancellationToken)
    {
        var existingCodes = await dbContext.Employees
            .AsNoTracking()
            .Where(e => EF.Functions.ILike(e.EmployeeCode, "NV%", LikePattern.Escape))
            .Select(e => e.EmployeeCode)
            .ToListAsync(cancellationToken);

        var max = 0;
        var used = new HashSet<string>(existingCodes, StringComparer.OrdinalIgnoreCase);
        foreach (var code in existingCodes)
        {
            if (code.Length > 2 && int.TryParse(code[2..], out var number) && number > max)
            {
                max = number;
            }
        }

        var next = max + 1;
        string candidate;
        do
        {
            candidate = $"NV{next:D3}";
            next++;
        }
        while (used.Contains(candidate));

        return candidate;
    }

    public async Task<UserAccountDetailDto> UpdateAccountAsync(
        Guid id,
        UpdateUserAccountRequestDto request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var account = await dbContext.Accounts
            .Include(candidate => candidate.Employee)
            .Include(candidate => candidate.UserRoles)
            .SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken)
            ?? throw new NotFoundException("Tài khoản", id);

        if (account.Employee.Status == EmployeeStatus.Terminated)
        {
            throw new ValidationException("Không thể chỉnh sửa tài khoản của nhân sự đã nghỉ việc.");
        }

        var roleExists = await dbContext.Roles
            .AsNoTracking()
            .AnyAsync(role => role.Id == request.RoleId && role.Status == RecordStatus.Active, cancellationToken);
        if (!roleExists)
        {
            throw new NotFoundException("Vai trò", request.RoleId);
        }

        var currentRoles = account.UserRoles.ToList();
        if (currentRoles.Count != 1 || currentRoles[0].RoleId != request.RoleId)
        {
            dbContext.UserRoles.RemoveRange(currentRoles);
            dbContext.UserRoles.Add(new UserRole
            {
                Id = Guid.NewGuid(),
                AccountId = account.Id,
                RoleId = request.RoleId,
            });
            account.UpdatedAt = DateTimeOffset.UtcNow;
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        return await GetAccountDetailAsync(account.Id, cancellationToken);
    }

    public async Task<ResetUserPasswordResultDto> ResetPasswordAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        var account = await LoadEditableAsync(id, cancellationToken);
        var temporaryPassword = TemporaryPassword.Generate();
        account.PasswordHash = passwordEncoder.Encode(temporaryPassword);
        account.MustChangePassword = true;
        account.FailedLoginAttempts = 0;
        account.UpdatedAt = DateTimeOffset.UtcNow;
        await dbContext.SaveChangesAsync(cancellationToken);

        // The old password must stop working everywhere, so every refresh token is dropped.
        await sessionStore.RevokeAllAsync(account.Id, cancellationToken);
        return new ResetUserPasswordResultDto(temporaryPassword);
    }

    public async Task<UserAccountDetailDto> LockAccountAsync(
        Guid actorAccountId,
        Guid id,
        CancellationToken cancellationToken = default)
    {
        if (actorAccountId == id)
        {
            throw new BusinessRuleException(ErrorCodes.CannotLockSelf);
        }

        var account = await LoadEditableAsync(id, cancellationToken);
        if (!account.IsLocked || account.LockedUntil is not null)
        {
            // An open-ended manual lock: LockedUntil stays null so it does not expire by itself.
            account.IsLocked = true;
            account.LockedUntil = null;
            account.UpdatedAt = DateTimeOffset.UtcNow;
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        await sessionStore.RevokeAllAsync(account.Id, cancellationToken);
        return await GetAccountDetailAsync(account.Id, cancellationToken);
    }

    public async Task<UserAccountDetailDto> UnlockAccountAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        var account = await LoadEditableAsync(id, cancellationToken);
        if (account.IsLocked || account.FailedLoginAttempts != 0)
        {
            account.IsLocked = false;
            account.LockedUntil = null;
            account.FailedLoginAttempts = 0;
            account.UpdatedAt = DateTimeOffset.UtcNow;
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        return await GetAccountDetailAsync(account.Id, cancellationToken);
    }

    private async Task<Account> LoadEditableAsync(Guid id, CancellationToken cancellationToken)
    {
        var account = await dbContext.Accounts
            .Include(candidate => candidate.Employee)
            .SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken)
            ?? throw new NotFoundException("Tài khoản", id);

        if (account.Employee.Status == EmployeeStatus.Terminated)
        {
            throw new ValidationException("Không thể thao tác trên tài khoản của nhân sự đã nghỉ việc.");
        }

        return account;
    }

    private static string ResolveStatus(Account account) =>
        account.Employee.Status == EmployeeStatus.Terminated
            ? "EMPLOYEE_TERMINATED"
            : account.IsLocked ? "LOCKED" : "ACTIVE";

    private static (Guid? BranchId, string? BranchCode, string? BranchName) ResolveBranch(
        Guid departmentId,
        DepartmentHierarchy hierarchy)
    {
        if (!hierarchy.Nodes.ContainsKey(departmentId))
        {
            return (null, null, null);
        }

        var rootId = hierarchy.BranchRoot(departmentId);
        return hierarchy.Nodes.TryGetValue(rootId, out var root) && root.Level == DepartmentLevelType.Branch
            ? (root.Id, root.Code, root.Name)
            : (null, null, null);
    }

    private static string SuggestUsername(string email, string employeeCode)
    {
        var atIdx = email.IndexOf('@', StringComparison.Ordinal);
        var prefix = atIdx > 0 ? email[..atIdx] : employeeCode;
        var sanitized = Regex.Replace(prefix.ToLowerInvariant(), "[^a-z0-9._-]", "");
        return sanitized.Length >= 3 ? sanitized : employeeCode.ToLowerInvariant();
    }

    private static string FormatAuditEvent(string action, string? changedColumns) =>
        action switch
        {
            "Create" => "Tạo tài khoản",
            "Update" when changedColumns != null && changedColumns.Contains("PasswordHash") => "Đổi mật khẩu",
            "Update" when changedColumns != null && changedColumns.Contains("IsLocked") => "Cập nhật trạng thái khóa",
            "Update" => "Cập nhật tài khoản",
            "Delete" or "SoftDelete" => "Xóa tài khoản",
            _ => action,
        };

    private static string FormatAuthAction(string action) =>
        action switch
        {
            "LOGIN_SUCCESS" => "Đăng nhập thành công",
            "LOGIN_FAILED" => "Đăng nhập thất bại",
            "LOGIN_BLOCKED" => "Đăng nhập bị chặn (tài khoản khóa)",
            "LOGOUT" => "Đăng xuất",
            "PASSWORD_CHANGED" => "Đổi mật khẩu",
            _ => action,
        };
}
