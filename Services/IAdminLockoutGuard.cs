namespace HrmsLogin.Services;

public interface IAdminLockoutGuard
{
    /// <summary>
    /// Counts all distinct active, non-locked users who currently hold full access (CanView && CanEdit)
    /// to Access Right Setup via an active, non-deleted user group with a currently valid membership.
    /// </summary>
    Task<int> GetEligibleAdminCountAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Checks whether removing the user (or removing them from the specified group) would leave zero
    /// eligible administrators across the entire system.
    /// </summary>
    Task<bool> WouldRemoveLastEligibleAdminAsync(long userId, long? removingFromRoleId = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Checks whether deactivating or deleting the specified role would leave zero eligible administrators
    /// across the entire system.
    /// </summary>
    Task<bool> WouldGroupActionRemoveLastEligibleAdminAsync(long roleId, CancellationToken cancellationToken = default);
}
