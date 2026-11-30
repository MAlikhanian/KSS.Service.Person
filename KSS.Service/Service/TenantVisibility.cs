using System.Security.Claims;
using KSS.Repository.IRepository;
using KSS.Service.IService;
using Microsoft.AspNetCore.Http;

namespace KSS.Service.Service
{
    /// <inheritdoc cref="ITenantVisibility"/>
    public class TenantVisibility : ITenantVisibility, ICompanyManagementGuard
    {
        public const string SuperAdminRole = "SuperAdmin";

        private readonly ICompanyPersonService _companyPersonService;
        private readonly IRoleAccessRepository _roleAccessRepository;
        private readonly IHttpContextAccessor? _httpContextAccessor;
        private HashSet<Guid>? _visible;
        private bool? _unrestricted;

        public TenantVisibility(
            ICompanyPersonService companyPersonService,
            IRoleAccessRepository roleAccessRepository,
            IHttpContextAccessor? httpContextAccessor = null)
        {
            _companyPersonService = companyPersonService;
            _roleAccessRepository = roleAccessRepository;
            _httpContextAccessor = httpContextAccessor;
        }

        private ClaimsPrincipal? User =>
            _httpContextAccessor?.HttpContext?.User is { Identity.IsAuthenticated: true } user ? user : null;

        public Guid? CallerPersonId
        {
            get
            {
                var raw = User?.FindFirstValue("personId") ?? User?.FindFirstValue(ClaimTypes.NameIdentifier);
                return Guid.TryParse(raw, out var id) ? id : null;
            }
        }

        public bool IsSuperAdmin => User?.IsInRole(SuperAdminRole) == true;

        public async Task<bool> IsUnrestrictedAsync()
        {
            if (_unrestricted is bool known) return known;
            if (User == null) return (_unrestricted = false).Value;
            if (IsSuperAdmin) return (_unrestricted = true).Value;

            var roleIds = User.FindAll("roleId")
                .Select(c => Guid.TryParse(c.Value, out var id) ? id : Guid.Empty)
                .Where(id => id != Guid.Empty)
                .Distinct()
                .ToList();
            _unrestricted = roleIds.Count > 0
                && await _roleAccessRepository.CountAsync(ra => ra.PersonId == null && roleIds.Contains(ra.GrantedToRoleId)) > 0;
            return _unrestricted.Value;
        }

        public async Task<HashSet<Guid>> VisiblePersonIdsAsync()
        {
            if (_visible != null) return _visible;
            var callerId = CallerPersonId;
            if (callerId == null) return _visible = new HashSet<Guid>();

            var visible = new HashSet<Guid> { callerId.Value };
            foreach (var companyId in await _companyPersonService.ListCompanyIdsByPersonAsync(callerId.Value))
                foreach (var personId in await _companyPersonService.ListPersonIdsByCompanyAsync(companyId))
                    visible.Add(personId);
            return _visible = visible;
        }

        public async Task<bool> CanSeeAsync(Guid personId) =>
            await IsUnrestrictedAsync() || (await VisiblePersonIdsAsync()).Contains(personId);

        public async Task<bool> CanManageAsync(Guid companyId)
        {
            if (IsSuperAdmin) return true;
            var callerId = CallerPersonId;
            return callerId != null && await _companyPersonService.IsAssignedAsync(companyId, callerId.Value);
        }
    }
}
