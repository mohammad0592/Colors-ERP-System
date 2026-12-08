namespace Colors.Domain.Enums;

/// <summary>
/// Specification section 7. A ticket is open from the moment material leaves the
/// store until the leftover has been weighed back in.
/// </summary>
public enum IssueTicketStatus
{
    Open = 1,
    Closed = 2,

    /// <summary>
    /// Issued by mistake. Everything on it went back to the store when it was cancelled
    /// (specification section 19.27), so it used nothing.
    /// </summary>
    Cancelled = 3,

    /// <summary>
    /// Started but not issued (specification section 19.53): it has its number, its kind and
    /// its line, and what is typed on it so far, but nothing has left the store. Saved as
    /// the storekeeper goes; issued when it is complete; deleted if it is never needed.
    /// </summary>
    Draft = 4,
}
