namespace CTE.FileOrganizer.Application;

/// <summary>An exclusive execution/undo lease. Disposing it releases the lease.</summary>
public interface IExecutionLease : IDisposable
{
    bool IsHeld { get; }
}

/// <summary>Acquires the single execution/undo lease for the current user and application.</summary>
public interface IExecutionLeaseProvider
{
    /// <summary>Returns null when another execution or undo already holds the lease.</summary>
    IExecutionLease? TryAcquire();
}
