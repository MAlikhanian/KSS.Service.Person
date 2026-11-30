using System.Security.Claims;
using KSS.Repository.IRepository;
using KSS.Service.IService;
using Microsoft.AspNetCore.Http;

namespace KSS.Service.Service
{
    /// <summary>
    /// Guards the listing of a company's member ids. A caller may list the members of a
    /// company they belong to (active CompanyPerson row); a caller whose role holds a
    /// global RoleAccess grant (PersonId == NULL) may list any company. A caller without
    /// a person id on the token is refused.
    /// </summary>
    public class CompanyMembersReadGuard : ICompanyMembersReadGuard
    {
        private readonly ICompanyPersonService _companyPersonService;
        private readonly IRoleAccessRepository _roleAccessRepository;
        private readonly IHttpContextAccessor? _httpContextAccessor;

        public CompanyMembersReadGuard(
            ICompanyPersonService companyPersonService,
            IRoleAccessRepository roleAccessRepository,
            IHttpContextAccessor? httpContextAccessor = null)
        {
            _companyPersonService = companyPersonService;
            _roleAccessRepository = roleAccessRepository;
            _httpContextAccessor = httpContextAccessor;
        }

        public async Task<bool> CanListMembersAsync(Guid companyId)
        {
            var user = _httpContextAccessor?.HttpContext?.User;
            if (user?.Identity?.IsAuthenticated != true) return false;

            var raw = user.FindFirstValue("personId") ?? user.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!Guid.TryParse(raw, out var callerId)) return false;

            if (await _companyPersonService.IsAssignedAsync(companyId, callerId)) return true;

            var roleIds = user.FindAll("roleId")
                .Select(c => Guid.TryParse(c.Value, out var id) ? id : Guid.Empty)
                .Where(id => id != Guid.Empty)
                .Distinct()
                .ToList();
            if (roleIds.Count == 0) return false;

            var globalCount = await _roleAccessRepository.CountAsync(
                ra => ra.PersonId == null && roleIds.Contains(ra.GrantedToRoleId));
            return globalCount > 0;
        }
    }
}
