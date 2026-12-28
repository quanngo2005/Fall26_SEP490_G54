using System.Security.Claims;
using G54.Api.Controllers;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Models;
using G54.BLL.Dtos.TargetAllocation;
using G54.BLL.Dtos.TargetImport;
using G54.BLL.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace G54.UnitTests;

public sealed class TargetAssignmentControllerTests
{
    private static readonly Guid AccountId = Guid.NewGuid();

    private static FormFile MakeXlsxFile(string fileName = "import.xlsx", byte[]? content = null)
    {
        var bytes = content ?? [0x50, 0x4B, 0x03, 0x04, 0, 0, 0, 0];
        var stream = new MemoryStream(bytes);
        return new FormFile(stream, 0, bytes.Length, "file", fileName);
    }

    private static TargetAssignmentController CreateController(
        ITargetImportService? importService = null,
        ITargetSetupService? setupService = null)
    {
        return new TargetAssignmentController(
            importService ?? new StubTargetImportService(),
            setupService ?? new StubTargetSetupService(),
            new NoOpTargetPlanDraftService())
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    TraceIdentifier = "trace-ta-1",
                    User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", AccountId.ToString())], "test")),
                },
            },
        };
    }

    [Fact]
    public async Task GetImportTemplate_BuildsTheWorkbookFromTheKpiDictionaryOfTheBranch()
    {
        var dictionary = new KpiDictionaryDto("CN-HN", 2027, []);
        var importService = new StubTargetImportService { TemplateBytes = [1, 2, 3] };
        var controller = CreateController(importService: importService, setupService: new StubTargetSetupService { DictionaryResult = dictionary });

        var result = await controller.GetImportTemplate(Guid.NewGuid(), 2027, CancellationToken.None);

        var fileResult = Assert.IsType<FileContentResult>(result);
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", fileResult.ContentType);
        Assert.Equal("Mau-nhap-chi-tieu-2027.xlsx", fileResult.FileDownloadName);
        Assert.Equal([1, 2, 3], fileResult.FileContents);
        Assert.Same(dictionary, importService.LastDictionary);
    }

    [Fact]
    public async Task UpdateYearPlanDepartments_ForwardsTheRequestAndWrapsThePlan()
    {
        var plan = new YearPlanDto(Guid.NewGuid(), "CN-HN", 2027, true, "DRAFT", [2025, 2026], [], [], []);
        var setup = new StubTargetSetupService { YearPlanResult = plan };
        var request = new UpdateYearPlanDepartmentsRequest(plan.BranchId, 2027, [new YearPlanDepartmentKpiInput(Guid.NewGuid(), Guid.NewGuid())], null);

        var result = await CreateController(setupService: setup).UpdateYearPlanDepartments(request, CancellationToken.None);

        Assert.Same(plan, Assert.IsType<ApiResponse<YearPlanDto>>(Assert.IsType<OkObjectResult>(result.Result).Value).Data);
        Assert.Same(request, setup.LastYearPlanRequest);
    }

    [Fact]
    public async Task SaveYearPlanMonths_ForwardsTheRequestAndWrapsThePlan()
    {
        var plan = new YearPlanDto(Guid.NewGuid(), "CN-HN", 2027, true, "DRAFT", [2025, 2026], [], [], []);
        var setup = new StubTargetSetupService { YearPlanResult = plan };
        var controller = CreateController(setupService: setup);
        var request = new SaveYearPlanMonthsRequest(plan.BranchId, 2027, [new YearPlanMonthInput(Guid.NewGuid(), null, 4, [30m, 30m, 40m])]);

        var result = await controller.SaveYearPlanMonths(request, CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        Assert.Same(plan, Assert.IsType<ApiResponse<YearPlanDto>>(ok.Value).Data);
        Assert.Same(request, setup.LastYearPlanRequest);
    }

    [Fact]
    public async Task PreviewImport_WhenFileIsNull_ReturnsBadRequest()
    {
        var controller = CreateController();

        var result = await controller.PreviewImport(Guid.NewGuid(), 2026, null, CancellationToken.None);

        var bad = Assert.IsType<BadRequestObjectResult>(result.Result);
        var envelope = Assert.IsType<ApiResponse>(bad.Value);
        Assert.False(envelope.Success);
        Assert.Equal(ErrorCodes.ValidationError, envelope.ErrorCode);
    }

    [Fact]
    public async Task PreviewImport_WhenFileHasInvalidExtension_ReturnsBadRequest()
    {
        var controller = CreateController();
        var file = MakeXlsxFile("test.txt");

        var result = await controller.PreviewImport(Guid.NewGuid(), 2026, file, CancellationToken.None);

        var bad = Assert.IsType<BadRequestObjectResult>(result.Result);
        var envelope = Assert.IsType<ApiResponse>(bad.Value);
        Assert.False(envelope.Success);
        Assert.Equal(ErrorCodes.ValidationError, envelope.ErrorCode);
    }

    [Fact]
    public async Task PreviewImport_WhenFileHasInvalidSignature_ReturnsBadRequest()
    {
        var controller = CreateController();
        var file = MakeXlsxFile("test.xlsx", [0x00, 0x00, 0x00, 0x00]);

        var result = await controller.PreviewImport(Guid.NewGuid(), 2026, file, CancellationToken.None);

        var bad = Assert.IsType<BadRequestObjectResult>(result.Result);
        var envelope = Assert.IsType<ApiResponse>(bad.Value);
        Assert.False(envelope.Success);
        Assert.Equal(ErrorCodes.ValidationError, envelope.ErrorCode);
    }

    [Fact]
    public async Task PreviewImport_WhenFileIsValid_ReturnsOkWithPreviewDto()
    {
        var branchId = Guid.NewGuid();
        var preview = new TargetImportPreviewDto(
            "import.xlsx", branchId, 2026,
            new TargetImportSummaryDto(10, 10, 0, 10, 0, 0, 0),
            new TargetImportQuarterRatiosDto(25, 25, 25, 25),
            [],
            []);
        var importService = new StubTargetImportService { PreviewResult = preview };
        var controller = CreateController(importService: importService);

        var result = await controller.PreviewImport(branchId, 2026, MakeXlsxFile(), CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        var envelope = Assert.IsType<ApiResponse<TargetImportPreviewDto>>(ok.Value);
        Assert.True(envelope.Success);
        Assert.Same(preview, envelope.Data);
    }

    [Fact]
    public async Task CommitImport_WhenFileIsInvalid_ReturnsBadRequest()
    {
        var controller = CreateController();

        var result = await controller.CommitImport(Guid.NewGuid(), 2026, null, false, CancellationToken.None);

        var bad = Assert.IsType<BadRequestObjectResult>(result.Result);
        var envelope = Assert.IsType<ApiResponse>(bad.Value);
        Assert.False(envelope.Success);
        Assert.Equal(ErrorCodes.ValidationError, envelope.ErrorCode);
    }

    [Fact]
    public async Task CommitImport_WhenFileIsValid_Returns201CreatedWithCommitResult()
    {
        var branchId = Guid.NewGuid();
        var commitResult = new TargetImportCommitResultDto(branchId, 2026, [], 10, 0, false);
        var importService = new StubTargetImportService { CommitResult = commitResult };
        var controller = CreateController(importService: importService);

        var result = await controller.CommitImport(branchId, 2026, MakeXlsxFile(), true, CancellationToken.None);

        var status = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(StatusCodes.Status201Created, status.StatusCode);
        var envelope = Assert.IsType<ApiResponse<TargetImportCommitResultDto>>(status.Value);
        Assert.True(envelope.Success);
        Assert.Same(commitResult, envelope.Data);
        Assert.True(importService.LastRemoveKpisNotInFile);
    }

    [Fact]
    public async Task GetSetup_ReturnsOkWithSetupDto()
    {
        var branchId = Guid.NewGuid();
        var setup = new TargetSetupDto(
            Guid.NewGuid(), true, DateTimeOffset.UtcNow, 5, "QUARTERS", "IN_PROGRESS",
            new TargetSetupQuartersMetadataDto(4, 4),
            new TargetSetupAllocationMetadataDto(2, 5),
            false, []);
        var setupService = new StubTargetSetupService { SetupResult = setup };
        var controller = CreateController(setupService: setupService);

        var result = await controller.GetSetup(branchId, 2026, CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        var envelope = Assert.IsType<ApiResponse<TargetSetupDto>>(ok.Value);
        Assert.True(envelope.Success);
        Assert.Same(setup, envelope.Data);
    }

    [Fact]
    public async Task GetAllAllocations_ReturnsOkWithKpiAllocationDtoList()
    {
        var branchYearId = Guid.NewGuid();
        var alloc = new KpiAllocationDto(
            Guid.NewGuid(), "KPI 1", "VND", "WORK",
            new BranchTargetValuesDto(100, 25, 25, 25, 25),
            [],
            new AllocationTotalsDto(100, 25, 25, 25, 25),
            new AllocationRemainingDto(0, 0, 0, 0, 0),
            []);
        var setupService = new StubTargetSetupService { AllAllocationsResult = [alloc] };
        var controller = CreateController(setupService: setupService);

        var result = await controller.GetAllAllocations(branchYearId, CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        var envelope = Assert.IsType<ApiResponse<IReadOnlyList<KpiAllocationDto>>>(ok.Value);
        Assert.True(envelope.Success);
        Assert.Same(setupService.AllAllocationsResult, envelope.Data);
    }

    [Fact]
    public async Task Publish_ReturnsOkWithPublishResult()
    {
        var branchYearId = Guid.NewGuid();
        var publishResult = new PublishResultDto(DateTimeOffset.UtcNow, 1, 4, 3, 12);
        var setupService = new StubTargetSetupService { PublishResult = publishResult };
        var controller = CreateController(setupService: setupService);

        var result = await controller.Publish(branchYearId, CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        var envelope = Assert.IsType<ApiResponse<PublishResultDto>>(ok.Value);
        Assert.True(envelope.Success);
        Assert.Same(publishResult, envelope.Data);
    }

    [Fact]
    public async Task PublishEmployees_ReturnsOkWithPublishEmployeesResult()
    {
        var deptYearId = Guid.NewGuid();
        var publishResult = new PublishEmployeesResultDto(DateTimeOffset.UtcNow, Guid.NewGuid(), 2027, 5, 20);
        var setupService = new StubTargetSetupService { PublishEmployeesResult = publishResult };
        var controller = CreateController(setupService: setupService);

        var result = await controller.PublishEmployees(deptYearId, CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        var envelope = Assert.IsType<ApiResponse<PublishEmployeesResultDto>>(ok.Value);
        Assert.True(envelope.Success);
        Assert.Same(publishResult, envelope.Data);
    }

    private sealed class StubTargetImportService : ITargetImportService
    {
        public byte[] TemplateBytes { get; set; } = [0x50, 0x4B, 0x03, 0x04];
        public TargetImportPreviewDto PreviewResult { get; set; } = null!;
        public TargetImportCommitResultDto CommitResult { get; set; } = null!;

        public KpiDictionaryDto? LastDictionary { get; private set; }

        public bool LastRemoveKpisNotInFile { get; private set; }

        public byte[] BuildTemplate(KpiDictionaryDto dictionary)
        {
            LastDictionary = dictionary;
            return TemplateBytes;
        }

        public Task<TargetImportPreviewDto> PreviewAsync(
            Guid branchId, int year, string fileName, Stream file, Guid userId, CancellationToken cancellationToken) =>
            Task.FromResult(PreviewResult);

        public Task<TargetImportCommitResultDto> CommitAsync(
            Guid branchId, int year, string fileName, Stream file, bool removeKpisNotInFile, Guid userId, CancellationToken cancellationToken)
        {
            LastRemoveKpisNotInFile = removeKpisNotInFile;
            return Task.FromResult(CommitResult);
        }
    }

    private sealed class StubTargetSetupService : ITargetSetupService
    {
        public IReadOnlyList<KpiAllocationDto> AllAllocationsResult { get; set; } = [];
        public TargetSetupDto SetupResult { get; set; } = null!;
        public PublishResultDto PublishResult { get; set; } = null!;

        public Task<IReadOnlyList<KpiAllocationDto>> GetAllAllocationsAsync(Guid branchYearId, Guid userId, CancellationToken cancellationToken) =>
            Task.FromResult(AllAllocationsResult);

        public Task<TargetSetupDto> GetSetupAsync(Guid branchId, int year, Guid userId, CancellationToken cancellationToken) =>
            Task.FromResult(SetupResult);

        public Task<PublishResultDto> PublishAsync(Guid branchYearId, Guid userId, CancellationToken cancellationToken) =>
            Task.FromResult(PublishResult);

        public EmployeeAllocationDto EmployeeAllocationResult { get; set; } = null!;
        public PublishEmployeesResultDto PublishEmployeesResult { get; set; } = null!;

        public Task<PublishEmployeesResultDto> PublishEmployeesAsync(Guid deptYearId, Guid userId, CancellationToken cancellationToken) =>
            Task.FromResult(PublishEmployeesResult);

        public RemindDepartmentManagerResultDto RemindResult { get; set; } = null!;

        public Task<EmployeeAllocationDto> AdjustEmployeeAllocationAsync(
            Guid deptYearId, AdjustEmployeeAllocationRequest request, Guid userId, CancellationToken cancellationToken) =>
            Task.FromResult(EmployeeAllocationResult);

        public Task<RemindDepartmentManagerResultDto> RemindDepartmentManagerAsync(
            Guid branchYearId, Guid departmentId, Guid userId, CancellationToken cancellationToken) =>
            Task.FromResult(RemindResult);

        public List<TargetNodeDto> TreeNodes { get; set; } = [];

        public Task<List<TargetNodeDto>> GetTreeAsync(
            Guid branchId, int year, int? compareYear, Guid userId, CancellationToken ct = default) =>
            Task.FromResult(TreeNodes);

        public YearPlanDto YearPlanResult { get; set; } = null!;
        public object? LastYearPlanRequest { get; private set; }

        public Task<PlanCompletionDto> GetPlanCompletionAsync(Guid departmentId, int year, int? quarter, Guid userId, CancellationToken cancellationToken) =>
            Task.FromResult(new PlanCompletionDto(year, quarter, 12, 0, 0, 0, 0, 0, [], new PlanCompletionTrendDto(0, [], [])));

        public Task<IReadOnlyList<YearPlanSummaryDto>> ListYearPlansAsync(Guid branchId, Guid userId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<YearPlanSummaryDto>>([]);

        public Task<YearPlanDto> GetYearPlanAsync(Guid branchId, int year, Guid userId, CancellationToken cancellationToken) =>
            Task.FromResult(YearPlanResult);

        public Task<YearPlanDto> GetYearPlanAsync(Guid branchId, int year, IReadOnlyList<Guid> withKpis, Guid userId, CancellationToken cancellationToken) =>
            Task.FromResult(YearPlanResult);

        public Task<YearPlanEmployeesDto> GetYearPlanEmployeesAsync(Guid branchId, int year, Guid userId, CancellationToken cancellationToken) =>
            Task.FromResult(new YearPlanEmployeesDto(year, []));

        public Task<YearPlanDto> CreateYearPlanAsync(CreateYearPlanRequest request, Guid userId, CancellationToken cancellationToken)
        {
            LastYearPlanRequest = request;
            return Task.FromResult(YearPlanResult);
        }

        public Task<YearPlanDto> UpdateYearPlanKpisAsync(UpdateYearPlanKpisRequest request, Guid userId, CancellationToken cancellationToken)
        {
            LastYearPlanRequest = request;
            return Task.FromResult(YearPlanResult);
        }

        public KpiDictionaryDto DictionaryResult { get; set; } = null!;

        public Task<KpiDictionaryDto> GetKpiDictionaryAsync(Guid branchId, int year, Guid userId, CancellationToken cancellationToken) =>
            Task.FromResult(DictionaryResult);

        public Task<YearPlanDto> UpdateYearPlanDepartmentsAsync(UpdateYearPlanDepartmentsRequest request, Guid userId, CancellationToken cancellationToken)
        {
            LastYearPlanRequest = request;
            return Task.FromResult(YearPlanResult);
        }

        public Task DeleteYearPlanAsync(Guid branchId, int year, Guid userId, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<YearPlanDto> SaveYearPlanCellsAsync(SaveYearPlanCellsRequest request, Guid userId, CancellationToken cancellationToken)
        {
            LastYearPlanRequest = request;
            return Task.FromResult(YearPlanResult);
        }

        public Task<YearPlanDto> SaveYearPlanQuartersAsync(SaveYearPlanQuartersRequest request, Guid userId, CancellationToken cancellationToken)
        {
            LastYearPlanRequest = request;
            return Task.FromResult(YearPlanResult);
        }

        public Task<YearPlanDto> SaveYearPlanMonthsAsync(SaveYearPlanMonthsRequest request, Guid userId, CancellationToken cancellationToken)
        {
            LastYearPlanRequest = request;
            return Task.FromResult(YearPlanResult);
        }
    }
}
