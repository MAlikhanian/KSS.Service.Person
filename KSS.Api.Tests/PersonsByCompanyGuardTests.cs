using KSS.Api.Controller;
using KSS.Entity;
using KSS.Repository.IRepository;
using KSS.Service.IService;
using KSS.Service.Service;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace KSS.Api.Tests
{
    /// <summary>
    /// Listing a company's member ids needs membership of that company, or a role with a
    /// global RoleAccess grant. Real guard and real controller action over in-memory data.
    /// </summary>
    public class PersonsByCompanyGuardTests
    {
        private static readonly Guid Company = Guid.Parse("01900000-0000-7000-8000-e0e0000000c1");
        private static readonly Guid OtherCompany = Guid.Parse("01900000-0000-7000-8000-e0e0000000c2");
        private static readonly Guid Member = Guid.Parse("01900000-0000-7000-8000-e0e0000000a1");
        private static readonly Guid Outsider = Guid.Parse("01900000-0000-7000-8000-e0e0000000a2");
        private static readonly Guid AdminRole = Guid.Parse("01900000-0000-7000-8000-e0e0000000e1");
        private static readonly Guid ScopedRole = Guid.Parse("01900000-0000-7000-8000-e0e0000000e2");

        private static ICompanyPersonService Memberships() => Fake<ICompanyPersonService>.Create(new()
        {
            ["IsAssignedAsync"] = (m, args) =>
                Task.FromResult((Guid)args![0]! == Company && (Guid)args[1]! == Member),
            ["ListPersonIdsByCompanyAsync"] = (m, args) =>
                Task.FromResult(new List<Guid> { Member }),
        });

        private static IRoleAccessRepository RoleGrants() => Fakes.Repository<IRoleAccessRepository, RoleAccess>(new[]
        {
            new RoleAccess { Id = Guid.NewGuid(), PersonId = null, GrantedToRoleId = AdminRole },      // global
            new RoleAccess { Id = Guid.NewGuid(), PersonId = Member, GrantedToRoleId = ScopedRole },   // one person only
        });

        private static CompanyMembersReadGuard Guard(IHttpContextAccessor caller) =>
            new(Memberships(), RoleGrants(), caller);

        // ── The guard ────────────────────────────────────────────────────────────

        [Fact]
        public async Task A_member_may_list_their_own_company()
        {
            Assert.True(await Guard(Fakes.Caller(Fakes.User(true, Member))).CanListMembersAsync(Company));
        }

        [Fact]
        public async Task A_member_may_not_list_another_company()
        {
            Assert.False(await Guard(Fakes.Caller(Fakes.User(true, Member))).CanListMembersAsync(OtherCompany));
        }

        [Fact]
        public async Task A_non_member_is_refused()
        {
            Assert.False(await Guard(Fakes.Caller(Fakes.User(true, Outsider))).CanListMembersAsync(Company));
            // A per-person RoleAccess grant is not a global one.
            Assert.False(await Guard(Fakes.Caller(Fakes.User(true, Outsider, new[] { ScopedRole }))).CanListMembersAsync(Company));
            // A permission claim does not stand in for membership.
            Assert.False(await Guard(Fakes.Caller(Fakes.User(true, Outsider, null, "Person.Information.Read"))).CanListMembersAsync(Company));
        }

        [Fact]
        public async Task A_global_RoleAccess_holder_may_list_any_company()
        {
            Assert.True(await Guard(Fakes.Caller(Fakes.User(true, Outsider, new[] { AdminRole }))).CanListMembersAsync(Company));
            Assert.True(await Guard(Fakes.Caller(Fakes.User(true, Outsider, new[] { ScopedRole, AdminRole }))).CanListMembersAsync(OtherCompany));
        }

        [Fact]
        public async Task A_caller_without_a_person_id_or_unauthenticated_is_refused()
        {
            Assert.False(await Guard(Fakes.Caller(Fakes.User(true, null, new[] { AdminRole }))).CanListMembersAsync(Company));
            Assert.False(await Guard(Fakes.Caller(Fakes.User(false, Member))).CanListMembersAsync(Company));
            Assert.False(await new CompanyMembersReadGuard(Memberships(), RoleGrants(), null).CanListMembersAsync(Company));
        }

        // ── The action ───────────────────────────────────────────────────────────

        [Fact]
        public async Task The_action_returns_403_when_the_guard_refuses()
        {
            var controller = new CompanyPersonController(Memberships());
            var result = await controller.PersonsByCompany(Company, Guard(Fakes.Caller(Fakes.User(true, Outsider))));
            Assert.IsType<ForbidResult>(result.Result);
        }

        [Fact]
        public async Task The_action_returns_the_ids_when_the_guard_allows()
        {
            var controller = new CompanyPersonController(Memberships());
            var result = await controller.PersonsByCompany(Company, Guard(Fakes.Caller(Fakes.User(true, Member))));
            var ok = Assert.IsType<OkObjectResult>(result.Result);
            Assert.Equal(new List<Guid> { Member }, ok.Value);
        }

        [Fact]
        public void The_guard_is_registered_by_the_application()
        {
            var services = new Microsoft.Extensions.DependencyInjection.ServiceCollection();
            // The application's own registration method, not a copy of what it registers.
            KSS.Api.ServiceExtention.PersonServiceExtention.AddPersonServiceExtention(
                services, new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build());
            Assert.Contains(services, d => d.ServiceType == typeof(ICompanyMembersReadGuard)
                                           && d.ImplementationType == typeof(CompanyMembersReadGuard));
        }
    }
}
