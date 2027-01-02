using System.Reflection;
using Colors.Domain.Entities.Barcodes;
using Colors.Domain.Entities.Inventory;
using Colors.Domain.Entities.MasterData;
using Colors.Domain.Entities.Packaging;
using Colors.Domain.Entities.Production;
using Colors.Domain.Entities.Recipes;
using Colors.Domain.Entities.Shifts;
using Colors.Domain.Entities.Stocktaking;
using Colors.Domain.Entities.System;
using Colors.Domain.Enums;
using Colors.Infrastructure.Identity;
using Colors.Infrastructure.Persistence.Seed;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Colors.Infrastructure.Persistence;

/// <summary>
/// The single database context for the whole system.
///
/// Inherits the Identity tables (users, roles, the join between them, claims, logins,
/// tokens) and will gain the factory tables as each phase is built.
///
/// Entity configuration lives in <c>Persistence/Configurations</c>, one file per entity,
/// rather than in a single growing <see cref="OnModelCreating"/>.
/// </summary>
public class ColorsDbContext(DbContextOptions<ColorsDbContext> options)
    : IdentityDbContext<ApplicationUser, ApplicationRole, int>(options)
{
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();

    // Master data — specification section 4.
    public DbSet<ProductionLine> ProductionLines => Set<ProductionLine>();
    public DbSet<Shift> Shifts => Set<Shift>();
    public DbSet<Unit> Units => Set<Unit>();
    public DbSet<MaterialCategory> MaterialCategories => Set<MaterialCategory>();
    public DbSet<Material> Materials => Set<Material>();
    public DbSet<MaterialPackaging> MaterialPackagings => Set<MaterialPackaging>();
    public DbSet<Color> Colors => Set<Color>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<MovementType> MovementTypes => Set<MovementType>();
    public DbSet<ProductColourCode> ProductColourCodes => Set<ProductColourCode>();

    // Inventory — specification section 6.
    public DbSet<MaterialInventory> MaterialInventory => Set<MaterialInventory>();
    public DbSet<MaterialInventoryMovement> MaterialInventoryMovements =>
        Set<MaterialInventoryMovement>();

    // Material issue and return — specification section 7.
    public DbSet<MaterialIssueTicket> MaterialIssueTickets => Set<MaterialIssueTicket>();
    public DbSet<MaterialIssueTicketLine> MaterialIssueTicketLines =>
        Set<MaterialIssueTicketLine>();

    // Line 1, the mixer and extruder — specification section 8.
    public DbSet<Batch> Batches => Set<Batch>();
    public DbSet<Roll> Rolls => Set<Roll>();

    public DbSet<RollNumberCounter> RollNumberCounters => Set<RollNumberCounter>();
    public DbSet<RollTestReport> RollTestReports => Set<RollTestReport>();

    // Line 2, thermoforming — specification section 9.
    public DbSet<ThermoProduction> ThermoProductions => Set<ThermoProduction>();
    public DbSet<ThermoTestReport> ThermoTestReports => Set<ThermoTestReport>();
    public DbSet<QualitySample> QualitySamples => Set<QualitySample>();
    public DbSet<PalletDispatch> PalletDispatches => Set<PalletDispatch>();
    public DbSet<ThermoBagAddition> ThermoBagAdditions => Set<ThermoBagAddition>();
    public DbSet<ProducedBag> ProducedBags => Set<ProducedBag>();
    public DbSet<BagNumberCounter> BagNumberCounters => Set<BagNumberCounter>();

    // Pallets and packaging — specification section 10.
    public DbSet<WoodenPallet> WoodenPallets => Set<WoodenPallet>();
    public DbSet<PalletNumberCounter> PalletNumberCounters => Set<PalletNumberCounter>();
    public DbSet<BagPalletAssignment> BagPalletAssignments => Set<BagPalletAssignment>();
    public DbSet<PackagingConsumption> PackagingConsumptions => Set<PackagingConsumption>();
    public DbSet<PackagingConsumptionLine> PackagingConsumptionLines =>
        Set<PackagingConsumptionLine>();

    // The recycler — specification section 11.
    public DbSet<RecycledContainer> RecycledContainers => Set<RecycledContainer>();

    public DbSet<ExtruderPreset> ExtruderPresets => Set<ExtruderPreset>();

    public DbSet<ExtruderSetup> ExtruderSetups => Set<ExtruderSetup>();

    public DbSet<ThermoProductChange> ThermoProductChanges => Set<ThermoProductChange>();

    public DbSet<ThermoRunCarryOver> ThermoRunCarryOvers => Set<ThermoRunCarryOver>();

    public DbSet<RollFormula> RollFormulas => Set<RollFormula>();

    public DbSet<Stocktake> Stocktakes => Set<Stocktake>();

    public DbSet<StocktakeScan> StocktakeScans => Set<StocktakeScan>();

    public DbSet<StocktakeChange> StocktakeChanges => Set<StocktakeChange>();

    public DbSet<RollGeneralCode> RollGeneralCodes => Set<RollGeneralCode>();

    public DbSet<MaterialIssueDraftLine> MaterialIssueDraftLines => Set<MaterialIssueDraftLine>();

    public DbSet<RollFormulaIngredient> RollFormulaIngredients => Set<RollFormulaIngredient>();

    public DbSet<RecycledContainerDraw> RecycledContainerDraws => Set<RecycledContainerDraw>();

    public DbSet<ContainerNumberCounter> ContainerNumberCounters => Set<ContainerNumberCounter>();

    // The audit log — specification section 15. Written by an interceptor and by the API
    // layer's refusal path, never by business code, and never edited or deleted.
    public DbSet<AuditEntry> AuditEntries => Set<AuditEntry>();

    // Barcodes — specification section 12. One table for rolls, bags and pallets.
    public DbSet<Barcode> Barcodes => Set<Barcode>();

    public DbSet<PrintJob> PrintJobs => Set<PrintJob>();
    public DbSet<ProductType> ProductTypes => Set<ProductType>();

    // Recipes — specification section 5.
    public DbSet<RecipeFamily> RecipeFamilies => Set<RecipeFamily>();
    public DbSet<RecipeVersion> RecipeVersions => Set<RecipeVersion>();
    public DbSet<RecipeIngredient> RecipeIngredients => Set<RecipeIngredient>();

    // Shift reports — specification section 2.
    public DbSet<ShiftReport> ShiftReports => Set<ShiftReport>();
    public DbSet<ShiftLine> ShiftLines => Set<ShiftLine>();
    public DbSet<ShiftWorker> ShiftWorkers => Set<ShiftWorker>();
    public DbSet<ShiftWorkerRole> ShiftWorkerRoles => Set<ShiftWorkerRole>();

    public DbSet<StaffMember> StaffMembers => Set<StaffMember>();

    // Who of the factory's own list has been added already — section 19.71.
    public DbSet<SeededPerson> SeededPeople => Set<SeededPerson>();

    // Which reports have been entered into the accounting system — section 19.73.
    public DbSet<DeportedReport> DeportedReports => Set<DeportedReport>();

    // Tomorrow's shifts, planned the day before — specification section 19.30.
    public DbSet<ScheduledShift> ScheduledShifts => Set<ScheduledShift>();
    public DbSet<ScheduledShiftLine> ScheduledShiftLines => Set<ScheduledShiftLine>();

    /// <summary>
    /// Hands out the recipe numbers the factory says out loud — "recipe 8".
    ///
    /// A sequence rather than MAX + 1, for two reasons: a discarded draft must not
    /// free its number for a different formula, and two supervisors writing recipes
    /// at the same moment must not be handed the same number.
    /// </summary>
    public const string RecipeNumberSequence = "recipe_number_seq";

    /// <summary>
    /// One sequence per barcode type, for the same reasons: two tablets printing at
    /// the same moment must not be handed the same value, and a scrapped roll must
    /// never free its code for a different one (specification section 12).
    /// </summary>
    /// <summary>
    /// The number on the paper ticket the worker carries. A sequence so two tickets
    /// can never share one, and an abandoned ticket never frees its number.
    /// </summary>
    public const string IssueTicketNumberSequence = "issue_ticket_number_seq";

    /// <summary>The number the factory says out loud — "batch 47". Never reused.</summary>
    public const string BatchNumberSequence = "batch_number_seq";

    /// <summary>Same again for pallets, so "pallet 12" has one answer for ever.</summary>
    public const string PalletNumberSequence = "pallet_number_seq";

    public const string RollBarcodeSequence = "roll_barcode_seq";
    public const string BagBarcodeSequence = "bag_barcode_seq";
    public const string PalletBarcodeSequence = "pallet_barcode_seq";

    public static string BarcodeSequenceFor(BarcodeObjectType objectType) => objectType switch
    {
        BarcodeObjectType.Roll => RollBarcodeSequence,
        BarcodeObjectType.Bag => BagBarcodeSequence,
        BarcodeObjectType.Pallet => PalletBarcodeSequence,
        _ => throw new ArgumentOutOfRangeException(nameof(objectType), objectType, "No barcode sequence for this type."),
    };

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.HasSequence<int>(RecipeNumberSequence).StartsAt(1).IncrementsBy(1);
        builder.HasSequence<int>(IssueTicketNumberSequence).StartsAt(1).IncrementsBy(1);
        builder.HasSequence<int>(BatchNumberSequence).StartsAt(1).IncrementsBy(1);
        builder.HasSequence<int>(PalletNumberSequence).StartsAt(1).IncrementsBy(1);

        foreach (var sequence in new[]
                 {
                     RollBarcodeSequence,
                     BagBarcodeSequence,
                     PalletBarcodeSequence,
                 })
        {
            builder.HasSequence<long>(sequence).StartsAt(1).IncrementsBy(1);
        }

        builder.ApplyConfigurationsFromAssembly(Assembly.GetExecutingAssembly());
    }
}
