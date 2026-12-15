namespace Colors.Infrastructure.Persistence.Seed;

/// <summary>
/// One person of the factory's list that this database has already been given
/// (specification section 19.71).
///
/// Without it the seeder could not tell somebody never added from somebody added and then
/// deleted, and a person the administrator deleted would be back after the next restart.
/// </summary>
public class SeededPerson
{
    public int Id { get; set; }

    /// <summary>Who, as the list in the code names them: <c>user:EMP007</c>, <c>worker:Raed</c>.</summary>
    public required string Key { get; set; }

    public DateTimeOffset SeededAt { get; set; }
}
