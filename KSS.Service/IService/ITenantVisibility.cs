namespace KSS.Service.IService
{
    /// <summary>
    /// Who the current caller is and which persons they may see by tenancy. Shared by the read
    /// scopes and the membership checks so they all use one definition.
    /// </summary>
    public interface ITenantVisibility
    {
        /// <summary>The caller's person id from the token, or null.</summary>
        Guid? CallerPersonId { get; }

        /// <summary>True if the caller holds the SuperAdmin role.</summary>
        bool IsSuperAdmin { get; }

        /// <summary>
        /// True if the caller is unrestricted by tenancy: SuperAdmin, or a role holding a global
        /// RoleAccess grant (PersonId NULL), the same rule the member-list guard uses.
        /// </summary>
        Task<bool> IsUnrestrictedAsync();

        /// <summary>
        /// The caller plus every active member of every company the caller is an active member
        /// of. Empty for a caller with no person id: it fails closed.
        /// </summary>
        Task<HashSet<Guid>> VisiblePersonIdsAsync();

        /// <summary>True if the caller is unrestricted, or the person is in <see cref="VisiblePersonIdsAsync"/>.</summary>
        Task<bool> CanSeeAsync(Guid personId);
    }

    /// <summary>Who may change a company's membership.</summary>
    public interface ICompanyManagementGuard
    {
        /// <summary>True for SuperAdmin, or for a caller who is an active member of the company.</summary>
        Task<bool> CanManageAsync(Guid companyId);
    }
}
