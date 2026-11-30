using System.Linq.Expressions;
using System.Reflection;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;

namespace KSS.Api.Tests
{
    /// <summary>
    /// A stand-in for any interface: each call is answered by the handler registered for
    /// the method's name, and an unexpected call fails the test. No mocking package needed.
    /// </summary>
    public class Fake<T> : DispatchProxy where T : class
    {
        private Dictionary<string, Func<MethodInfo, object?[]?, object?>> _handlers = new();

        public static T Create(Dictionary<string, Func<MethodInfo, object?[]?, object?>>? handlers = null)
        {
            var proxy = Create<T, Fake<T>>();
            ((Fake<T>)(object)proxy)._handlers = handlers ?? new();
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod != null && _handlers.TryGetValue(targetMethod.Name, out var handler))
                return handler(targetMethod, args);
            throw new InvalidOperationException($"Unexpected call: {typeof(T).Name}.{targetMethod?.Name}");
        }
    }

    public static class Fakes
    {
        /// <summary>
        /// Answers ToListAsync(Expression) and CountAsync(Expression) over an in-memory list,
        /// the two repository calls the code under test makes.
        /// </summary>
        public static TRepo Repository<TRepo, TEntity>(IEnumerable<TEntity> rows)
            where TRepo : class where TEntity : class
        {
            Func<object?[]?, Func<TEntity, bool>> predicate = args =>
                ((Expression<Func<TEntity, bool>>)args![0]!).Compile();

            return Fake<TRepo>.Create(new()
            {
                ["ToListAsync"] = (m, args) =>
                {
                    if (args?.Length != 1 || args[0] is not Expression<Func<TEntity, bool>>)
                        throw new InvalidOperationException("Unexpected ToListAsync overload");
                    return Task.FromResult<IEnumerable<TEntity>>(rows.Where(predicate(args)).ToList());
                },
                ["CountAsync"] = (m, args) =>
                {
                    if (args?.Length != 1 || args[0] is not Expression<Func<TEntity, bool>>)
                        throw new InvalidOperationException("Unexpected CountAsync overload");
                    return Task.FromResult(rows.Count(predicate(args)));
                },
            });
        }

        public static IHttpContextAccessor Caller(ClaimsPrincipal user) =>
            new HttpContextAccessor { HttpContext = new DefaultHttpContext { User = user } };

        public static ClaimsPrincipal User(bool authenticated, Guid? personId = null, IEnumerable<Guid>? roleIds = null, params string[] permissions)
        {
            var claims = new List<Claim>();
            if (personId != null) claims.Add(new Claim("personId", personId.Value.ToString()));
            claims.AddRange((roleIds ?? Array.Empty<Guid>()).Select(r => new Claim("roleId", r.ToString())));
            claims.AddRange(permissions.Select(p => new Claim("permission", p)));
            return new ClaimsPrincipal(new ClaimsIdentity(claims, authenticated ? "Bearer" : null));
        }
    }
}
