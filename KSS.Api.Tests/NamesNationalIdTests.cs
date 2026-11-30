using AutoMapper;
using KSS.Entity;
using KSS.Helper.Authorization;
using KSS.Repository.IRepository;
using KSS.Service.IService;
using KSS.Service.Service;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace KSS.Api.Tests
{
    /// <summary>
    /// The bulk name lookup returns the national ID only to callers holding a case
    /// permission. Everyone else still gets the names, with an empty national ID. The
    /// service under test is the real PersonService over in-memory repositories.
    /// </summary>
    public class NamesNationalIdTests
    {
        // Built from short parts: the source never holds a whole national code.
        private static readonly string StoredCodeA = "00" + "1234" + "5678";
        private static readonly string StoredCodeB = "00" + "8765" + "4321";

        private static readonly Guid PersonA = Guid.Parse("01900000-0000-7000-8000-e0e00000000a");
        private static readonly Guid PersonB = Guid.Parse("01900000-0000-7000-8000-e0e00000000b");

        private static PersonService Service(ClaimsPrincipalHolder caller)
        {
            var persons = new[]
            {
                new Person { Id = PersonA, NationalId = StoredCodeA },
                new Person { Id = PersonB, NationalId = StoredCodeB },
            };
            var translations = new[]
            {
                new Translation { PersonId = PersonA, LanguageId = 12, FirstName = "FirstA", LastName = "LastA" },
                new Translation { PersonId = PersonB, LanguageId = 12, FirstName = "FirstB", LastName = "LastB" },
            };

            return new PersonService(
                Fake<IMapper>.Create(),
                Fakes.Repository<IPersonRepository, Person>(persons),
                Fakes.Repository<ITranslationRepository, Translation>(translations),
                Fake<IAccessRepository>.Create(),
                Fake<IRoleAccessRepository>.Create(),
                Fake<IAccessService>.Create(),
                Fake<IPersonAccessChecker>.Create(),
                Fake<IEmploymentRepository>.Create(),
                Fake<ICurrentCompany>.Create(),
                Fake<ICompanyPersonService>.Create(),
                Fake<ICompanyPersonRepository>.Create(),
                caller.Accessor);
        }

        public sealed class ClaimsPrincipalHolder
        {
            public IHttpContextAccessor Accessor { get; }
            public ClaimsPrincipalHolder(params string[] permissions) =>
                Accessor = Fakes.Caller(Fakes.User(authenticated: true, Guid.NewGuid(), null, permissions));
        }

        public static IEnumerable<object[]> CasePermissions =>
            NationalIdDisclosure.Permissions.Select(p => new object[] { p });

        // ── The rule itself ──────────────────────────────────────────────────────

        [Fact]
        public void The_rule_names_exactly_the_three_case_permissions()
        {
            Assert.Equal(
                new[] { "CustomerRisk.Case.Read", "CustomerRisk.Search.Read", "CustomerRisk.Case.Modify" },
                NationalIdDisclosure.Permissions);
        }

        [Theory]
        [MemberData(nameof(CasePermissions))]
        public void A_case_permission_may_read_the_national_id(string permission)
        {
            Assert.True(NationalIdDisclosure.MayRead(Fakes.User(true, Guid.NewGuid(), null, permission)));
        }

        [Fact]
        public void Other_callers_may_not_read_the_national_id()
        {
            Assert.False(NationalIdDisclosure.MayRead(null));
            Assert.False(NationalIdDisclosure.MayRead(Fakes.User(true, Guid.NewGuid())));
            Assert.False(NationalIdDisclosure.MayRead(Fakes.User(true, Guid.NewGuid(), null, "Person.Information.Read")));
            Assert.False(NationalIdDisclosure.MayRead(Fakes.User(true, Guid.NewGuid(), null, "Person.Information.Modify")));
            Assert.False(NationalIdDisclosure.MayRead(Fakes.User(true, Guid.NewGuid(), null, "customerrisk.case.read")));
            // A claim on an unauthenticated identity does not count.
            Assert.False(NationalIdDisclosure.MayRead(Fakes.User(false, Guid.NewGuid(), null, "CustomerRisk.Case.Read")));
        }

        // ── Through the real service ─────────────────────────────────────────────

        [Theory]
        [MemberData(nameof(CasePermissions))]
        public async Task A_case_holder_gets_names_and_national_ids(string permission)
        {
            var result = await Service(new ClaimsPrincipalHolder(permission)).GetNamesByIdsAsync(new[] { PersonA, PersonB });

            Assert.Equal(2, result.Count);
            var a = result.Single(r => r.Id == PersonA);
            Assert.Equal(StoredCodeA, a.NationalId);
            Assert.Equal("FirstA", a.FirstName);
            Assert.Equal("LastA", a.LastName);
            Assert.Equal(StoredCodeB, result.Single(r => r.Id == PersonB).NationalId);
        }

        [Theory]
        [InlineData]
        [InlineData("Person.Information.Read")]
        [InlineData("Person.Information.Read", "Person.Information.Modify")]
        public async Task Anyone_else_gets_the_names_with_an_empty_national_id(params string[] permissions)
        {
            var result = await Service(new ClaimsPrincipalHolder(permissions)).GetNamesByIdsAsync(new[] { PersonA, PersonB });

            Assert.Equal(2, result.Count);
            Assert.All(result, r => Assert.Equal(string.Empty, r.NationalId));
            var a = result.Single(r => r.Id == PersonA);
            Assert.Equal("FirstA", a.FirstName);
            Assert.Equal("LastA", a.LastName);
            Assert.Equal("FirstB", result.Single(r => r.Id == PersonB).FirstName);
        }
    }
}
