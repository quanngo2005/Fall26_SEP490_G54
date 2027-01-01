using G54.DAL.Auditing;
using G54.DAL.Entities;
using G54.DAL.Repositories;
using G54.DAL.Uow;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace G54.DAL;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddDataAccess(this IServiceCollection services, string connectionString)
    {
        var dataSourceBuilder = new NpgsqlDataSourceBuilder(connectionString);
        // The filtered lists are short queries with many subqueries: PostgreSQL overrates their cost and spends about a
        // second compiling (JIT) what runs in a few milliseconds.
        dataSourceBuilder.ConnectionStringBuilder.Options ??= "-c jit=off";
        dataSourceBuilder.MapEnum<DepartmentLevelType>("department_level_type");
        dataSourceBuilder.MapEnum<EmployeeStatus>("employee_status");
        dataSourceBuilder.MapEnum<RecordStatus>("record_status");
        dataSourceBuilder.MapEnum<BusinessObjectiveStatus>("business_objective_status");
        dataSourceBuilder.MapEnum<BusinessCampaignStatus>("business_campaign_status");
        dataSourceBuilder.MapEnum<CampaignContactStatus>("campaign_contact_status");
        dataSourceBuilder.MapEnum<KpiStatus>("kpi_status");
        dataSourceBuilder.MapEnum<KpiAggregationType>("kpi_aggregation_type");
        dataSourceBuilder.MapEnum<KpiDirection>("kpi_direction");
        dataSourceBuilder.MapEnum<WorkPriority>("work_priority");
        dataSourceBuilder.MapEnum<WorkStatus>("work_status");
        dataSourceBuilder.MapEnum<HandoverStatus>("handover_status");
        dataSourceBuilder.MapEnum<SubmissionStatus>("submission_status");
        dataSourceBuilder.MapEnum<VerificationDecision>("verification_decision");
        dataSourceBuilder.MapEnum<VerifiedResultStatus>("verified_result_status");
        dataSourceBuilder.MapEnum<ActualProgressStatus>("actual_progress_status");
        dataSourceBuilder.MapEnum<RiskEventSeverity>("risk_event_severity");
        dataSourceBuilder.MapEnum<RiskEventStatus>("risk_event_status");
        dataSourceBuilder.MapEnum<AppealStatus>("appeal_status");
        dataSourceBuilder.MapEnum<PeriodType>("period_type");
        dataSourceBuilder.MapEnum<PeriodStatus>("period_status");
        dataSourceBuilder.MapEnum<EvaluationProfileStatus>("evaluation_profile_status");
        dataSourceBuilder.MapEnum<PerformanceEvaluationStatus>("performance_evaluation_status");
        dataSourceBuilder.MapEnum<PerformanceEvaluationHistoryAction>("performance_evaluation_history_action");
        dataSourceBuilder.MapEnum<TargetAssignmentStatus>("target_assignment_status");
        dataSourceBuilder.MapEnum<TargetSplitDimension>("target_split_dimension");
        dataSourceBuilder.MapEnum<TargetAssignmentFeedbackType>("target_assignment_feedback_type");
        var dataSource = dataSourceBuilder.Build();

        services.AddSingleton(dataSource);
        // Default actor/request context for non-HTTP callers (DbMigrator, seeders). The API layer
        // overrides this with HttpAuditContextProvider by registering it again after AddDataAccess.
        services.AddScoped<IAuditContextProvider, NullAuditContextProvider>();
        services.TryAddSingleton(TimeProvider.System);
        services.AddLogging();
        services.AddScoped<AuditSaveChangesInterceptor>();
        // Bind this context to its own enum mappings. Authentication registers a
        // separate NpgsqlDataSource with different CLR enum types in the same DI container.
        services.AddDbContext<AppDbContext>((sp, options) => options
            .UseNpgsql(dataSource)
            // target_assignment filters out secondary (DM stretch) rows on purpose: actual progress and feedback only
            // ever hang off primary rows, so their required navigations are not cut by the filter.
            .ConfigureWarnings(w => w.Ignore(CoreEventId.PossibleIncorrectRequiredNavigationWithQueryFilterInteractionWarning))
            .AddInterceptors(sp.GetRequiredService<AuditSaveChangesInterceptor>()));
        services.TryAddSingleton(new SeedDataOptions());
        services.AddScoped<DatabaseSeeder>();
        services.AddScoped(typeof(IRepository<>), typeof(Repository<>));
        services.AddScoped<IWorkRepository, WorkRepository>();
        services.AddScoped<ITargetAssignmentRepository, TargetAssignmentRepository>();
        services.AddScoped<ITargetAssignmentFeedbackRepository, TargetAssignmentFeedbackRepository>();
        services.AddScoped<IEvaluationPeriodRepository, EvaluationPeriodRepository>();
        services.AddScoped<IAuditLogRepository, AuditLogRepository>();
        services.AddScoped<IUnitOfWork, UnitOfWork>();
        return services;
    }
}
