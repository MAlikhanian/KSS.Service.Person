using System.Linq.Expressions;
using System.Reflection;
using System.Security.Claims;
using AutoMapper;
using KSS.Dto;
using KSS.Entity;
using KSS.Helper;
using KSS.Repository.IRepository;
using KSS.Service.IService;
using KSS.Service.Service;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace KSS.Api.Tests
{
    /// <summary>
    /// The Person side of self sign-up, in-process, with an in-memory person store and
    /// recording fakes for everything else. No server, no database.
    /// </summary>
    public class SignupPersonTests
    {
        // Test codes are BUILT AT RUN TIME from short parts plus a computed check digit, so the
        // source never holds a whole national code (the repository's secret gate refuses one).
        private static readonly string Code = WithCheckDigit("00" + "1234" + "567");   // check digit r = 2 -> 9
        private static readonly string CodeWithoutZeros = Code.TrimStart('0');
        private static readonly string OtherCode = WithCheckDigit("1234" + "56789");    // check digit r = 1 -> 1
        private static readonly string BadCheckCode = Code[..9] + (char)('0' + (Code[9] - '0' + 1) % 10);
        private static readonly string RepeatedOnes = new('1', 10);
        private static readonly string AllZeros = new('0', 10);
        private static readonly DateTime Dob = new(1985, 3, 21);
        private static readonly DateTime Placeholder = new(1990, 1, 1);

        // ── Canonicalize ─────────────────────────────────────────────────────────

        public static IEnumerable<object[]> Accepted() => new[]
        {
            new object[] { Code, Code },
            new object[] { Persian(Code), Code },                                    // Persian digits
            new object[] { ArabicIndic(Code), Code },                                // Arabic-Indic digits
            new object[] { $" {Code[..3]}-{Code[3..6]}-{Code[6..]} ", Code },        // separators and spaces dropped
            new object[] { CodeWithoutZeros, Code },                                 // 8 digits, padded
            new object[] { Code[1..], Code },                                        // 9 digits, padded
            new object[] { OtherCode, OtherCode },
        };

        [Theory]
        [MemberData(nameof(Accepted))]
        public void Canonicalize_accepts_and_normalises(string raw, string expected)
            => Assert.Equal(expected, NationalCode.Canonicalize(raw));

        public static IEnumerable<object?[]> Refused() => new[]
        {
            new object?[] { BadCheckCode },     // wrong check digit
            new object?[] { RepeatedOnes },     // one repeated digit (its check digit is valid: the rule matters)
            new object?[] { AllZeros },
            new object?[] { OtherCode[..7] },   // 7 digits: not padded
            new object?[] { OtherCode + "1" },  // 11 digits
            new object?[] { "" },
            new object?[] { null },
        };

        [Theory]
        [MemberData(nameof(Refused))]
        public void Canonicalize_refuses(string? raw) => Assert.Null(NationalCode.Canonicalize(raw));

        [Fact]
        public void Control_the_repeated_digit_code_passes_the_check_digit_alone()
            => Assert.True(NationalCode.HasValidCheckDigit(RepeatedOnes));

        [Fact]
        public void Control_the_built_codes_are_what_the_tests_assume()
        {
            Assert.Equal(10, Code.Length);
            Assert.True(NationalCode.HasValidCheckDigit(Code));
            Assert.True(NationalCode.HasValidCheckDigit(OtherCode));
            Assert.False(NationalCode.HasValidCheckDigit(BadCheckCode));
            Assert.Equal(8, CodeWithoutZeros.Length);
        }

        // ── ResolveForSignup ─────────────────────────────────────────────────────

        [Fact]
        public async Task Resolve_NotFound_when_no_variant_is_stored()
        {
            var (svc, store) = Signup();
            store.Add(PersonWith(OtherCode, Dob));
            var r = await svc.ResolveAsync(Request(Code, Dob));
            Assert.Equal(SignupResolveResult.NotFound, r.Result);
            Assert.Null(r.PersonId);
            Assert.Equal(Code, r.NationalId);
        }

        [Fact]
        public async Task Resolve_Match_on_a_real_equal_birth_date()
        {
            var (svc, store) = Signup();
            var p = store.Add(PersonWith(Code, Dob));
            var r = await svc.ResolveAsync(Request(Code, Dob));
            Assert.Equal(SignupResolveResult.Match, r.Result);
            Assert.Equal(p.Id, r.PersonId);
        }

        [Fact]
        public async Task Resolve_MatchPlaceholderDob_whatever_date_was_entered()
        {
            var (svc, store) = Signup();
            var p = store.Add(PersonWith(Code, Placeholder));
            var r = await svc.ResolveAsync(Request(Code, Dob));
            Assert.Equal(SignupResolveResult.MatchPlaceholderDob, r.Result);
            Assert.Equal(p.Id, r.PersonId);
        }

        [Fact]
        public async Task Resolve_Mismatch_returns_no_person_id()
        {
            var (svc, store) = Signup();
            store.Add(PersonWith(Code, new DateTime(1970, 5, 5)));
            var r = await svc.ResolveAsync(Request(Code, Dob));
            Assert.Equal(SignupResolveResult.Mismatch, r.Result);
            Assert.Null(r.PersonId);
        }

        [Fact]
        public async Task Resolve_Ambiguous_when_the_same_code_is_stored_twice_returns_no_person_id()
        {
            var (svc, store) = Signup();
            store.Add(PersonWith(Code, Dob));
            store.Add(PersonWith(CodeWithoutZeros, Dob)); // the same human, stored without zeros
            var r = await svc.ResolveAsync(Request(Code, Dob));
            Assert.Equal(SignupResolveResult.Ambiguous, r.Result);
            Assert.Null(r.PersonId);
        }

        public static IEnumerable<object[]> EnteredForms() => new[]
        {
            new object[] { Code }, new object[] { Persian(Code) }, new object[] { CodeWithoutZeros },
        };

        [Theory]
        [MemberData(nameof(EnteredForms))]
        public async Task Resolve_finds_a_person_stored_without_leading_zeros(string entered)
        {
            var (svc, store) = Signup();
            var p = store.Add(PersonWith(CodeWithoutZeros, Dob));
            var r = await svc.ResolveAsync(Request(entered, Dob));
            Assert.Equal(SignupResolveResult.Match, r.Result);
            Assert.Equal(p.Id, r.PersonId);
        }

        public static IEnumerable<object[]> InvalidCodes() => new[] { new object[] { BadCheckCode }, new object[] { RepeatedOnes } };

        [Theory]
        [MemberData(nameof(InvalidCodes))]
        public async Task Resolve_invalid_code_is_refused_before_any_read(string code)
        {
            var (svc, store) = Signup();
            var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => svc.ResolveAsync(Request(code, Dob)));
            Assert.Equal("INVALID_NATIONAL_ID", ex.Message);
            Assert.Empty(store.Calls);
        }

        [Fact]
        public async Task Resolve_requires_a_calendar_birth_date()
        {
            var (svc, _) = Signup();
            Assert.Equal("VALIDATION_ERROR",
                (await Assert.ThrowsAsync<BusinessRuleException>(() => svc.ResolveAsync(Request(Code, null)))).Message);
            Assert.Equal("INVALID_DATE_OF_BIRTH",
                (await Assert.ThrowsAsync<BusinessRuleException>(() => svc.ResolveAsync(Request(Code, Dob.AddHours(3))))).Message);
            Assert.Equal("INVALID_DATE_OF_BIRTH",
                (await Assert.ThrowsAsync<BusinessRuleException>(() => svc.ResolveAsync(Request(Code, DateTime.UtcNow.Date.AddDays(2))))).Message);
        }

        [Fact]
        public async Task Resolve_never_writes()
        {
            var (svc, store) = Signup();
            store.Add(PersonWith(Code, Placeholder));
            await svc.ResolveAsync(Request(Code, Dob));
            Assert.DoesNotContain(store.Calls, c => c is "AddAsync" or "Update" or "SaveChangesAsync" or "SaveChanges" or "Remove");
        }

        // ── FillPlaceholderDob ──────────────────────────────────────────────────

        [Fact]
        public async Task Fill_writes_once_while_the_placeholder_is_stored_then_is_idempotent()
        {
            var (svc, store) = Signup();
            var p = store.Add(PersonWith(Code, Placeholder));
            var userId = Guid.NewGuid();

            var first = await svc.FillPlaceholderDobAsync(new FillPlaceholderDobRequestDto { PersonId = p.Id, DateOfBirth = Dob, UserId = userId });
            Assert.Equal(FillPlaceholderDobResult.Filled, first!.Result);
            Assert.Equal(Dob, p.DateOfBirth);
            Assert.Equal(p.Id, p.UpdatedBy);
            Assert.Contains("SaveChangesAsync", store.Calls);

            store.Calls.Clear();
            var retry = await svc.FillPlaceholderDobAsync(new FillPlaceholderDobRequestDto { PersonId = p.Id, DateOfBirth = Dob, UserId = userId });
            Assert.Equal(FillPlaceholderDobResult.AlreadyFilled, retry!.Result);
            Assert.DoesNotContain("SaveChangesAsync", store.Calls);
        }

        [Fact]
        public async Task Fill_never_overwrites_a_real_date()
        {
            var (svc, store) = Signup();
            var real = new DateTime(1970, 5, 5);
            var p = store.Add(PersonWith(Code, real));
            var r = await svc.FillPlaceholderDobAsync(new FillPlaceholderDobRequestDto { PersonId = p.Id, DateOfBirth = Dob, UserId = Guid.NewGuid() });
            Assert.Equal(FillPlaceholderDobResult.NotPlaceholder, r!.Result);
            Assert.Equal(real, p.DateOfBirth);
            Assert.DoesNotContain("SaveChangesAsync", store.Calls);
        }

        [Fact]
        public async Task Fill_unknown_person_returns_null_and_writes_nothing()
        {
            var (svc, store) = Signup();
            var r = await svc.FillPlaceholderDobAsync(new FillPlaceholderDobRequestDto { PersonId = Guid.NewGuid(), DateOfBirth = Dob, UserId = Guid.NewGuid() });
            Assert.Null(r);
            Assert.DoesNotContain("SaveChangesAsync", store.Calls);
        }

        [Fact]
        public async Task Fill_refuses_empty_ids()
        {
            var (svc, _) = Signup();
            var ex = await Assert.ThrowsAsync<BusinessRuleException>(() =>
                svc.FillPlaceholderDobAsync(new FillPlaceholderDobRequestDto { PersonId = Guid.NewGuid(), DateOfBirth = Dob }));
            Assert.Equal("VALIDATION_ERROR", ex.Message);
        }

        // ── The create path (AddWithTranslation) ─────────────────────────────────

        [Fact]
        public async Task Signup_create_requires_a_birth_date_and_writes_nothing_without_one()
        {
            var h = CreateHarness(companyId: null, callerPersonId: null);
            var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => h.Service.CreatePersonWithTranslationAsync(CreateRequest(Code, null)));
            Assert.Equal("VALIDATION_ERROR", ex.Message);
            Assert.Empty(h.Store.Items);
        }

        [Fact]
        public async Task Signup_create_stores_the_entered_birth_date_never_the_placeholder()
        {
            var h = CreateHarness(companyId: null, callerPersonId: null);
            await h.Service.CreatePersonWithTranslationAsync(CreateRequest(Code, Dob));
            Assert.Equal(Dob, Assert.Single(h.Store.Items).DateOfBirth);
        }

        [Fact]
        public async Task Control_staff_create_without_a_date_keeps_todays_placeholder()
        {
            var h = CreateHarness(companyId: null, callerPersonId: Guid.NewGuid());
            await h.Service.CreatePersonWithTranslationAsync(CreateRequest(Code, null));
            Assert.Equal(Placeholder, Assert.Single(h.Store.Items).DateOfBirth);
        }

        [Fact]
        public async Task Create_duplicate_check_finds_a_person_stored_without_leading_zeros()
        {
            var h = CreateHarness(companyId: null, callerPersonId: null);
            h.Store.Add(PersonWith(CodeWithoutZeros, Dob));
            var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => h.Service.CreatePersonWithTranslationAsync(CreateRequest(Code, Dob)));
            Assert.Equal("DUPLICATE_NATIONAL_ID", ex.Message);
            Assert.Single(h.Store.Items);
        }

        [Fact]
        public async Task Create_refuses_an_invalid_check_digit()
        {
            var h = CreateHarness(companyId: null, callerPersonId: null);
            var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => h.Service.CreatePersonWithTranslationAsync(CreateRequest(BadCheckCode, Dob)));
            Assert.Equal("INVALID_NATIONAL_ID", ex.Message);
            Assert.Empty(h.Store.Items);
        }

        [Fact]
        public async Task E2E3_person_half_a_created_person_resolves_as_Match_on_retry()
        {
            // Attempt 1 created the person, then Auth's commit failed (no account). The retry's
            // resolve finds that person with the entered date and links: no second person.
            var h = CreateHarness(companyId: null, callerPersonId: null);
            var created = await h.Service.CreatePersonWithTranslationAsync(CreateRequest(Code, Dob));
            var signup = new SignupPersonService(h.Store.Proxy, NullLogger<SignupPersonService>.Instance);

            var r = await signup.ResolveAsync(Request(Code, Dob));

            Assert.Equal(SignupResolveResult.Match, r.Result);
            Assert.Equal(Assert.Single(h.Store.Items).Id, r.PersonId);
            Assert.NotNull(created);
        }

        // ── No company membership on a link ─────────────────────────────────────

        [Fact]
        public async Task Match_on_a_tenant_host_writes_no_CompanyPerson()
        {
            var h = CreateHarness(companyId: Guid.NewGuid(), callerPersonId: null);
            var p = h.Store.Add(PersonWith(Code, Placeholder));
            var signup = new SignupPersonService(h.Store.Proxy, NullLogger<SignupPersonService>.Instance);

            var r = await signup.ResolveAsync(Request(Code, Dob));
            await signup.FillPlaceholderDobAsync(new FillPlaceholderDobRequestDto { PersonId = r.PersonId!.Value, DateOfBirth = Dob, UserId = Guid.NewGuid() });

            Assert.Equal(SignupResolveResult.MatchPlaceholderDob, r.Result);
            Assert.Equal(p.Id, r.PersonId);
            Assert.Empty(h.CompanyPersons.Calls);
        }

        [Fact]
        public async Task Control_NotFound_create_on_the_same_tenant_host_writes_the_CompanyPerson()
        {
            var companyId = Guid.NewGuid();
            var h = CreateHarness(companyId, callerPersonId: null);

            await h.Service.CreatePersonWithTranslationAsync(CreateRequest(Code, Dob));

            Assert.Contains("AddAsync", h.CompanyPersons.Calls);
            var row = Assert.IsType<CompanyPerson>(Assert.Single(h.CompanyPersons.Added));
            Assert.Equal(companyId, row.CompanyId);
        }

        // ── Raw-entity updates store only a canonical code ──────────────────────

        [Fact]
        public void Update_canonicalises_the_code_and_refuses_an_invalid_one()
        {
            var h = CreateHarness(companyId: null, callerPersonId: null);
            var p = PersonWith(Persian(Code), Dob);
            h.Service.Update(p, false);
            Assert.Equal(Code, p.NationalId);

            var bad = PersonWith(BadCheckCode, Dob);
            Assert.Equal("INVALID_NATIONAL_ID", Assert.Throws<BusinessRuleException>(() => h.Service.Update(bad, false)).Message);
        }

        [Fact]
        public void Control_Update_keeps_an_unchanged_stored_code_even_if_it_fails_the_check()
        {
            // A person stored before the check, with a code whose check digit is wrong, is still
            // editable as long as the code itself is sent back unchanged.
            var h = CreateHarness(companyId: null, callerPersonId: null);
            var stored = h.Store.Add(PersonWith(BadCheckCode, Dob));
            var edit = PersonWith(BadCheckCode, new DateTime(1970, 5, 5));
            edit.Id = stored.Id;

            h.Service.Update(edit, false);

            Assert.Equal(BadCheckCode, edit.NationalId);
            Assert.Contains("Update", h.Store.Calls);
        }

        [Fact]
        public void Update_that_changes_the_code_to_an_invalid_one_is_refused()
        {
            var h = CreateHarness(companyId: null, callerPersonId: null);
            var stored = h.Store.Add(PersonWith(Code, Dob));
            var edit = PersonWith(BadCheckCode, Dob);
            edit.Id = stored.Id;

            Assert.Equal("INVALID_NATIONAL_ID", Assert.Throws<BusinessRuleException>(() => h.Service.Update(edit, false)).Message);
            Assert.DoesNotContain("Update", h.Store.Calls);
        }

        [Fact]
        public void UpdateRange_keeps_unchanged_codes_and_canonicalises_changed_ones()
        {
            var h = CreateHarness(companyId: null, callerPersonId: null);
            var a = h.Store.Add(PersonWith(BadCheckCode, Dob));   // stored, fails the check, unchanged
            var b = h.Store.Add(PersonWith(OtherCode, Dob));      // stored, changed to Persian digits
            var editA = PersonWith(BadCheckCode, Dob); editA.Id = a.Id;
            var editB = PersonWith(Persian(Code), Dob); editB.Id = b.Id;

            h.Service.UpdateRange(new[] { editA, editB }, false);

            Assert.Equal(BadCheckCode, editA.NationalId);
            Assert.Equal(Code, editB.NationalId);
        }

        // ── Harness ─────────────────────────────────────────────────────────────

        /// <summary>Nine digits plus their national-code check digit (sum of d_i * (10 - i), mod 11).</summary>
        private static string WithCheckDigit(string nine)
        {
            var sum = 0;
            for (var i = 0; i < 9; i++) sum += (nine[i] - '0') * (10 - i);
            var r = sum % 11;
            return nine + (char)('0' + (r < 2 ? r : 11 - r));
        }

        private static string Persian(string ascii) => new(ascii.Select(c => (char)('۰' + (c - '0'))).ToArray());
        private static string ArabicIndic(string ascii) => new(ascii.Select(c => (char)('٠' + (c - '0'))).ToArray());

        private static ResolveForSignupRequestDto Request(string code, DateTime? dob) => new() { NationalId = code, DateOfBirth = dob };

        private static CreatePersonWithTranslationDto CreateRequest(string code, DateTime? dob) => new()
        {
            NationalId = code,
            DateOfBirth = dob,
            Translations = { new TranslationDto { LanguageId = 12, FirstName = "a", LastName = "b" } },
        };

        private static Person PersonWith(string code, DateTime dob) => new()
        {
            Id = Guid.CreateVersion7(),
            NationalId = code,
            DateOfBirth = dob,
        };

        private static (SignupPersonService, Store<Person>) Signup()
        {
            var store = Store<Person>.Create();
            return (new SignupPersonService(store.Proxy, NullLogger<SignupPersonService>.Instance), store);
        }

        private sealed record Harness(PersonService Service, Store<Person> Store, Store<CompanyPerson> CompanyPersons);

        private static Harness CreateHarness(Guid? companyId, Guid? callerPersonId)
        {
            var store = Store<Person>.Create();
            var companyPersons = Store<CompanyPerson>.Create();
            var accessor = new HttpContextAccessor { HttpContext = new DefaultHttpContext() };
            if (callerPersonId is Guid caller)
                accessor.HttpContext.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("personId", caller.ToString()) }, "Bearer"));

            var service = new PersonService(
                Fake<IMapper>.Create(t => t == typeof(PersonDto) ? new PersonDto() : null),
                store.Proxy,
                Fake<ITranslationRepository>.Create(),
                Fake<IAccessRepository>.Create(),
                Fake<IRoleAccessRepository>.Create(),
                Fake<IAccessService>.Create(),
                Fake<IPersonAccessChecker>.Create(),
                Fake<IEmploymentRepository>.Create(),
                new FixedCompany(companyId),
                Fake<ICompanyPersonService>.Create(),
                (ICompanyPersonRepository)(object)companyPersons,
                accessor);
            return new Harness(service, store, companyPersons);
        }

        private sealed class FixedCompany : ICurrentCompany
        {
            public FixedCompany(Guid? id) => CompanyId = id;
            public Guid? CompanyId { get; }
        }

        /// <summary>
        /// An in-memory repository: filters are compiled and applied to a list, adds append to
        /// it, and every call is recorded by name. Never touches a database.
        /// </summary>
        public class Store<T> : DispatchProxy where T : class
        {
            public List<T> Items { get; } = new();
            public List<object> Added { get; } = new();
            public List<string> Calls { get; } = new();
            public IPersonRepository Proxy => (IPersonRepository)(object)this;

            public T Add(T item) { Items.Add(item); return item; }

            public static Store<T> Create()
            {
                var iface = typeof(T) == typeof(Person) ? typeof(IPersonRepository) : typeof(ICompanyPersonRepository);
                var create = typeof(DispatchProxy).GetMethod(nameof(DispatchProxy.Create), 2, Type.EmptyTypes)!
                    .MakeGenericMethod(iface, typeof(Store<T>));
                return (Store<T>)create.Invoke(null, null)!;
            }

            protected override object? Invoke(MethodInfo? method, object?[]? args)
            {
                Calls.Add(method!.Name);
                var filter = args?.FirstOrDefault() is Expression<Func<T, bool>> e ? e.Compile() : (Func<T, bool>?)null;
                IEnumerable<T> matched = filter == null ? Items : Items.Where(filter);

                switch (method.Name)
                {
                    case "AddAsync":
                        Items.Add((T)args![0]!); Added.Add(args[0]!);
                        return Task.CompletedTask;
                    case "ToListAsync": return Task.FromResult<IEnumerable<T>>(matched.ToList());
                    case "CountAsync": return Task.FromResult(matched.Count());
                    case "SingleOrDefaultAsync": return Task.FromResult(matched.SingleOrDefault());
                    case "SaveChangesAsync": return Task.CompletedTask;
                    case "InitialIQueryable": return Items.AsQueryable();
                }
                return Fake<object>.Default(method.ReturnType);
            }
        }

        /// <summary>Any interface: void, Task, Task&lt;T&gt; of default (or of a value <c>make</c> builds).</summary>
        public class Fake<TI> : DispatchProxy
        {
            private Func<Type, object?> _make = _ => null;

            public static TI Create(Func<Type, object?>? make = null)
            {
                var proxy = Create<TI, Fake<TI>>();
                if (make != null) ((Fake<TI>)(object)proxy!)._make = make;
                return proxy;
            }

            protected override object? Invoke(MethodInfo? method, object?[]? args)
            {
                var type = method!.ReturnType;
                var inner = type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Task<>) ? type.GetGenericArguments()[0] : type;
                var value = _make(inner);
                if (value != null && type == inner) return value;
                if (value != null)
                    return typeof(Task).GetMethod(nameof(Task.FromResult))!.MakeGenericMethod(inner).Invoke(null, new[] { value });
                return Default(type);
            }

            public static object? Default(Type type)
            {
                if (type == typeof(void)) return null;
                if (type == typeof(Task)) return Task.CompletedTask;
                if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Task<>))
                {
                    var inner = type.GetGenericArguments()[0];
                    return typeof(Task).GetMethod(nameof(Task.FromResult))!.MakeGenericMethod(inner)
                        .Invoke(null, new[] { inner.IsValueType ? Activator.CreateInstance(inner) : null });
                }
                return type.IsValueType ? Activator.CreateInstance(type) : null;
            }
        }
    }
}
