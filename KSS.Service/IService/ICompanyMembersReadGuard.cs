namespace KSS.Service.IService
{
    public interface ICompanyMembersReadGuard
    {
        /// <summary>
        /// True if the current caller may list the member ids of the company: the caller
        /// is an active member of it, or one of the caller's roles holds a global
        /// RoleAccess grant.
        /// </summary>
        Task<bool> CanListMembersAsync(Guid companyId);
    }
}
