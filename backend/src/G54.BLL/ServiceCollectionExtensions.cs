using G54.BLL.Common;
using G54.BLL.Common.Import.Reading;
using G54.BLL.Services;
using G54.BLL.Services.Import.BranchYearTarget;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace G54.BLL;

public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Makes <c>IOptions&lt;SystemParametersOptions&gt;</c> return the live snapshot (appsettings defaults overlaid with
    /// administrator overrides). Call after binding the "SystemParameters" section.
    /// </summary>
    public static IServiceCollection AddLiveSystemParameters(this IServiceCollection services)
    {
        services.AddSingleton<IOptions<SystemParametersOptions>, LiveSystemParametersOptions>();
        return services;
    }

    public static IServiceCollection AddBusinessLogic(this IServiceCollection services)
    {
        services.AddScoped<IHelloService, HelloService>();
        services.AddSingleton<IPasswordEncoder, PasswordEncoder>();
        services.AddSingleton<JwtTokenProvider>();
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IAdminAccountService, AdminAccountService>();
        services.AddScoped<IProfileService, ProfileService>();
        services.AddScoped<IWorkService, WorkService>();
        services.AddHttpClient("G54Queue", client => client.Timeout = TimeSpan.FromSeconds(5))
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
        services.AddScoped<QueueConnection>();
        services.AddScoped(sp => new QueueCounterService(sp.GetRequiredService<G54.DAL.Uow.IUnitOfWork>(), sp.GetRequiredService<QueueConnection>()));
        services.AddScoped(sp => new QueueLobbyService(sp.GetRequiredService<G54.DAL.Uow.IUnitOfWork>(), sp.GetRequiredService<IPermissionService>(), sp.GetRequiredService<QueueConnection>(), sp.GetRequiredService<Microsoft.Extensions.Configuration.IConfiguration>()));
        services.AddScoped<QueueWorkProjection>();
        services.AddHostedService<QueueWorkSync>();
        services.AddScoped<IKpiDefinitionService, KpiDefinitionService>();
        services.AddScoped<IKpiMappingService, KpiMappingService>();
        services.AddScoped<IBusinessObjectiveService, BusinessObjectiveService>();
        services.AddScoped<IWorkTypeService, WorkTypeService>();
        services.AddScoped<IWorkTypeMultiplierRequestService, WorkTypeMultiplierRequestService>();
        services.AddScoped<IPermissionService, PermissionService>();
        services.AddScoped<IStorageService, StorageService>();
        services.AddScoped<IEvidenceService, EvidenceService>();
        services.AddScoped<ICallRecordingService, CallRecordingService>();
        services.AddScoped<IWorkSubmissionValidator, WorkSubmissionValidator>();
        services.AddScoped<IEventBus, EventBus>();
        services.AddScoped<IResultSubmissionService, ResultSubmissionService>();
        services.AddScoped<IMySubmissionService, MySubmissionService>();
        services.AddScoped<IVerificationService, VerificationService>();
        services.AddScoped<IAppealService, AppealService>();
        services.AddScoped<IRiskEventService, RiskEventService>();
        services.AddScoped<IRiskEventScreenService, RiskEventScreenService>();
        services.AddSingleton<IQaSamplingPolicy, RandomQaSamplingPolicy>();
        services.AddScoped<IQualityAssuranceService, QualityAssuranceService>();
        services.AddScoped<IQaQueueService, QaQueueService>();
        services.AddScoped<IQaDashboardService, QaDashboardService>();
        services.AddScoped<IEvaluationPeriodService, EvaluationPeriodService>();
        services.AddScoped<IHandoverService, HandoverService>();
        services.AddScoped<INotifier, Notifier>();
        services.AddScoped<INotificationService, NotificationService>();
        services.AddScoped<IReconciliationService, ReconciliationService>();
        services.AddSingleton<ISystemAlertNotifier, SystemAlertNotifier>();
        services.AddScoped<IEmployeeService, EmployeeService>();
        services.AddScoped<ISidebarConfigurationService, SidebarConfigurationService>();
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<IDepartmentService, DepartmentService>();
        services.AddScoped<IJobPositionService, JobPositionService>();
        services.AddScoped<IAuditLogService, AuditLogService>();
        services.AddScoped<ISystemParameterService, SystemParameterService>();
        services.AddScoped<IEvaluationSettingsService, EvaluationSettingsService>();
        services.AddScoped<IRankingPolicyService, RankingPolicyService>();
        services.AddScoped<IRankingSlotQuotaService, RankingSlotQuotaService>();
        services.AddSingleton<SystemParameterStore>();
        services.AddHostedService<SystemParameterLoader>();
        services.AddSingleton<IPerformanceScoreFormula, PerformanceScoreFormula>();
        services.AddScoped<IPerformanceScoreCalculator, PerformanceScoreCalculator>();
        services.AddScoped<IPerformanceEvaluationService, PerformanceEvaluationService>();
        services.AddScoped<IPerformanceDashboardService, PerformanceDashboardService>();
        services.AddScoped<IMyDashboardService, MyDashboardService>();
        services.AddScoped<ITargetAssignmentService, TargetAssignmentService>();
        services.AddScoped<IWorkingDayCalendar, WeekdayWorkingDayCalendar>();
        services.AddScoped<IEvaluationService, EvaluationService>();
        services.AddScoped<IEvaluationProfileService, EvaluationProfileService>();
        services.AddScoped<CampaignAccess>();
        services.AddScoped<ICampaignService, CampaignService>();
        services.AddScoped<ICampaignCustomerService, CampaignCustomerService>();
        services.AddScoped<IMyCampaignService, MyCampaignService>();
        services.AddScoped<ITransactionImportService, TransactionImportService>();
        services.AddScoped<ITransactionImportTemplateProvider, TransactionImportTemplateProvider>();
        services.AddScoped<IServiceRatingImportService, ServiceRatingImportService>();
        services.AddScoped<IServiceRatingImportTemplateProvider, ServiceRatingImportTemplateProvider>();
        services.AddScoped<IWorkTransactionService, WorkTransactionService>();
        services.AddHostedService<WorkOverdueBackgroundService>();
        services.AddScoped<IHandoverEscalationService, HandoverEscalationService>();
        services.AddHostedService<HandoverEscalationBackgroundService>();

        services.AddScoped<IExcelSheetReader, ClosedXmlSheetReader>();
        services.AddScoped<IEmployeeImportService, EmployeeImportService>();
        services.AddScoped<ICampaignCustomerImportService, CampaignCustomerImportService>();
        services.AddScoped<BranchYearTargetImportDefinition>();
        services.AddScoped<BranchYearTargetCommitter>();
        services.AddScoped<ITargetImportService, TargetImportService>();
        services.AddScoped<ITargetSetupService, TargetSetupService>();
        services.AddScoped<ITargetPlanDraftService, TargetPlanDraftService>();
        services.AddScoped<IEmployeePlanService, EmployeePlanService>();
        services.AddScoped<IEmployeePeriodService, EmployeePeriodService>();
        services.AddScoped<ITargetSuggestionService, TargetSuggestionService>();
        services.AddScoped<ITargetChangeLogService, TargetChangeLogService>();
        services.AddScoped<IMyTargetsService, MyTargetsService>();
        return services;
    }
}
