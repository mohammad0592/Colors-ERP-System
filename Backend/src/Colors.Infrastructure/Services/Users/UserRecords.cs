using System.Runtime.CompilerServices;
using Colors.Domain.Entities.Shifts;
using Colors.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace Colors.Infrastructure.Services.Users;

/// <summary>
/// Whether anything in the factory's records names a person (specification section 19.70).
///
/// Asked of the model rather than from a list written here: some forty columns name a user —
/// who made the roll, who closed the shift, who tested it — and a table added next year must
/// count without anybody remembering this file. Every one is called <c>…UserId</c>.
/// </summary>
internal static class UserRecords
{
    public static async Task<bool> AnyAsync(ColorsDbContext db, int userId, CancellationToken cancellationToken)
    {
        // The factory's own tables only. The account's roles and sign-in tokens name it too,
        // but they are the account, not something it did, and go with it.
        var columns = db.Model.GetEntityTypes()
            .Where(e => e.ClrType.Assembly == typeof(ShiftReport).Assembly && e.GetTableName() is not null)
            .SelectMany(e => e.GetProperties()
                .Where(p => p.Name.EndsWith("UserId", StringComparison.Ordinal)
                            && (Nullable.GetUnderlyingType(p.ClrType) ?? p.ClrType) == typeof(int))
                .Select(p => (
                    Table: e.GetTableName()!,
                    Column: p.GetColumnName(StoreObjectIdentifier.Table(e.GetTableName()!, e.GetSchema())) ?? p.Name)))
            .Distinct();

        // The names come from the model, never from a request; the id goes as a parameter.
        var sql = string.Join(
            " OR ",
            columns.Select(c => $"EXISTS (SELECT 1 FROM \"{c.Table}\" WHERE \"{c.Column}\" = {{0}})"));

        return (await db.Database
                .SqlQuery<bool>(FormattableStringFactory.Create($"SELECT ({sql}) AS \"Value\"", userId))
                .ToListAsync(cancellationToken))
            .Single();
    }
}
