using Colors.Application.Common.Auditing;
using Colors.Application.Features.Audit;
using Colors.Application.Features.Authentication;
using Colors.Application.Features.Barcodes;
using Colors.Application.Features.Dashboard;
using Colors.Application.Features.Inventory;
using Colors.Application.Features.MaterialIssue;
using Colors.Application.Features.Production;
using Colors.Application.Features.MasterData;
using Colors.Application.Features.Quality;
using Colors.Application.Features.Recycler;
using Colors.Application.Features.Reports;
using Colors.Application.Features.Pallets;
using Colors.Application.Features.People;
using Colors.Application.Features.Recipes;
using Colors.Application.Features.ShiftReports;
using Colors.Application.Features.ShiftSchedule;
using Colors.Application.Features.Trace;
using Colors.Application.Features.Users;
using Colors.Application.Features.Thermo;
using Colors.Application.Features.Stocktaking;
using Colors.Infrastructure.Authentication;
using Colors.Infrastructure.Identity;
using Colors.Infrastructure.Persistence;
using Colors.Infrastructure.Persistence.Auditing;
using Colors.Infrastructure.Services.Audit;
using Colors.Infrastructure.Services.Barcodes;
using Colors.Infrastructure.Services.Dashboard;
using Colors.Infrastructure.Services.Inventory;
using Colors.Infrastructure.Services.MasterData;
using Colors.Infrastructure.Services.MaterialIssue;
using Colors.Infrastructure.Services.Production;
using Colors.Infrastructure.Services.ShiftSchedule;
using Colors.Infrastructure.Services.Quality;
using Colors.Infrastructure.Services.Recycler;
using Colors.Infrastructure.Services.Reports;
using Colors.Infrastructure.Services.Pallets;
using Colors.Infrastructure.Services.People;
using Colors.Infrastructure.Services.Recipes;
using Colors.Infrastructure.Services.ShiftReports;
using Colors.Infrastructure.Services.Trace;
using Colors.Infrastructure.Services.Users;
using Colors.Infrastructure.Services.Thermo;
using Colors.Infrastructure.Services.Stocktaking;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Colors.Infrastructure;

/// <summary>
/// Registers everything Infrastructure provides. Program.cs calls one method
/// instead of knowing about DbContext, Npgsql or Identity.
/// </summary>
public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("ColorsDb")
            ?? throw new InvalidOperationException(
                "Connection string 'ColorsDb' was not found. " +
                "In development set it with: dotnet user-secrets set \"ConnectionStrings:ColorsDb\" \"...\"");

        // Who is acting. The API layer registers a real one over this; here it is
        // nobody, which is the truth for the seeder, a migration and the tests.
        services.TryAddScoped<ICurrentActor, NoActor>();
        services.TryAddScoped<ICurrentEntry, NoEntry>();

        // Scoped, because it asks who is acting and that is a per-request question.
        services.AddScoped<AuditInterceptor>();

        services.AddDbContext<ColorsDbContext>((provider, options) =>
            options
                .UseNpgsql(connectionString, npgsql =>
                    npgsql.MigrationsAssembly(typeof(ColorsDbContext).Assembly.FullName))
                // On the context rather than in the services, so no business code has to
                // remember to write the audit log and none of it can forget
                // (specification section 15).
                .AddInterceptors(provider.GetRequiredService<AuditInterceptor>()));

        services
            .AddIdentityCore<ApplicationUser>(options =>
            {
                // Passwords. Workers type these on a tablet with gloves, so the rules
                // stay reachable while still being hashed and never recoverable.
                options.Password.RequiredLength = 8;
                options.Password.RequireDigit = true;
                options.Password.RequireLowercase = true;
                options.Password.RequireUppercase = false;
                options.Password.RequireNonAlphanumeric = false;

                // Lockout — five wrong tries locks the account for five minutes.
                options.Lockout.MaxFailedAccessAttempts = 5;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(5);
                options.Lockout.AllowedForNewUsers = true;

                // The employee number is the login name, so it must be unique and may
                // contain letters and digits only.
                options.User.RequireUniqueEmail = false;
                options.User.AllowedUserNameCharacters =
                    "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";
            })
            .AddRoles<ApplicationRole>()
            .AddEntityFrameworkStores<ColorsDbContext>();

        // No AddDefaultTokenProviders(): those tokens exist for self-service password
        // reset and email confirmation. Specification section 3 gives password resets to
        // administrators only, and the factory has no email, so an administrator sets a
        // new password directly. It also keeps this layer free of the ASP.NET framework.

        // Token settings are validated when the application starts, not when the first
        // worker tries to log in. A missing or too-short signing key stops the server
        // immediately, with a message saying what is wrong.
        services.AddOptions<JwtOptions>()
            .Bind(configuration.GetSection(JwtOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        // The clock, injected rather than called directly, so tests can move time.
        services.TryAddSingleton(TimeProvider.System);

        services.AddSingleton<JwtTokenGenerator>();
        services.AddScoped<IAuthenticationService, AuthenticationService>();

        // Master data (specification section 4).
        services.AddScoped<IProductionLineService, ProductionLineService>();
        services.AddScoped<Colors.Application.Features.Recipes.IRollFormulaService, Services.Recipes.RollFormulaService>();
        services.AddScoped<IShiftService, ShiftService>();
        services.AddScoped<IUnitService, UnitService>();
        services.AddScoped<IMaterialCategoryService, MaterialCategoryService>();
        services.AddScoped<IColorService, ColorService>();
        services.AddScoped<IProductService, ProductService>();
        services.AddScoped<IProductCodeService, ProductCodeService>();
        services.AddScoped<IRollGeneralCodeService, RollGeneralCodeService>();
        services.AddScoped<IStocktakeService, StocktakeService>();
        services.AddScoped<IProductTypeService, ProductTypeService>();
        services.AddScoped<IMaterialService, MaterialService>();

        // Recipes (specification section 5).
        services.AddScoped<IRecipeService, RecipeService>();

        // Shift reports (specification section 2).
        services.AddScoped<IShiftReportService, ShiftReportService>();

        // Tomorrow's shifts, planned the day before (specification section 19.30). The
        // zone is read once, at startup, so a wrong name stops the API there and then.
        var factoryZone = FactoryClock.ZoneFrom(configuration["Factory:TimeZone"]);
        services.AddSingleton(provider => new FactoryClock(provider.GetRequiredService<TimeProvider>(), factoryZone));
        services.AddScoped<IShiftScheduleService, ShiftScheduleService>();

        // People, read only — every screen that has to name somebody.
        services.AddScoped<IPeopleService, PeopleService>();

        // User administration (specification section 3). The administrator's job.
        services.AddScoped<IUserService, UserService>();

        // The audit log, read only (specification section 15). Nothing writes a line
        // from business code, and nothing edits or deletes one.
        services.AddScoped<IAuditService, AuditService>();

        // Inventory (specification section 6). The ledger is shared: issue tickets
        // move stock too, and two copies of the locking would drift apart.
        services.AddScoped<StockLedger>();
        services.AddScoped<IInventoryService, InventoryService>();

        // Material issue and return (specification section 7).
        services.AddScoped<IMaterialIssueService, MaterialIssueService>();

        // Barcodes (specification section 12) — needed from the extruder onwards.
        services.AddScoped<IBarcodeService, BarcodeService>();

        // Line 1, the mixer and extruder (specification section 8).
        services.AddScoped<IProductionService, ProductionService>();
        services.AddScoped<IExtruderSetupService, ExtruderSetupService>();

        // Line 2, thermoforming (specification section 9).
        services.AddScoped<IThermoService, ThermoService>();

        // Pallets and packaging (specification section 10).
        services.AddScoped<IPalletService, PalletService>();

        // Line 3, the recycler (specification section 11).
        services.AddScoped<IRecyclerService, RecyclerService>();
        services.AddScoped<IQualityService, QualityService>();

        // Rolls, bags and pallets as stock, and the labels that go on them
        // (specification sections 8 to 12).
        services.AddScoped<IProducedStockService, ProducedStockService>();

        // Reports (specification section 13). Read-only over what already exists.
        services.AddScoped<IReportsService, ReportsService>();
        services.AddScoped<IThermoShiftReportService, ThermoShiftReportService>();
        services.AddScoped<IExtruderShiftReportService, ExtruderShiftReportService>();
        services.AddScoped<Colors.Application.Features.Staff.IStaffService, Colors.Infrastructure.Services.Staff.StaffService>();
        services.AddScoped<Colors.Application.Features.Printing.IPrintQueueService, Colors.Infrastructure.Services.Printing.PrintQueueService>();
        services.AddSingleton<IThermoShiftReportExcel, Colors.Infrastructure.Reports.ThermoShiftReportExcel>();
        services.AddSingleton<IExtruderShiftReportExcel, Colors.Infrastructure.Reports.ExtruderShiftReportExcel>();
        services.AddScoped<IRecycleShiftReportService, RecycleShiftReportService>();
        services.AddSingleton<IRecycleShiftReportExcel, Colors.Infrastructure.Reports.RecycleShiftReportExcel>();
        services.AddScoped<IMonthlyReportService, MonthlyReportService>();
        services.AddSingleton<IMonthlyReportExcel, Colors.Infrastructure.Reports.MonthlyReportExcel>();
        services.AddScoped<IStocktakeReportService, StocktakeReportService>();
        services.AddSingleton<IStocktakeReportExcel, Colors.Infrastructure.Reports.StocktakeReportExcel>();
        services.AddSingleton<IQualityShiftReportExcel, Colors.Infrastructure.Reports.QualityShiftReportExcel>();

        services.AddScoped<IDeportedReportService, DeportedReportService>();

        // The home screen. Reads the shift's figures through the reports service, so the
        // two can never tell different stories about the same shift.
        services.AddScoped<IDashboardService, DashboardService>();

        // Where one thing came from, and what it became (specification section 13).
        services.AddScoped<ITraceService, TraceService>();

        return services;
    }
}
