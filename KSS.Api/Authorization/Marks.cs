namespace KSS.Api.Authorization
{
    /// <summary>
    /// Allow-list marks read by <see cref="KSS.Api.Filters.FailClosedAuthorizationFilter"/>.
    /// Every Person action must carry one of these, an explicit [HasPermission], or a
    /// permission-group mapping; anything else is refused. Each mark takes a reason so the
    /// allow-list documents itself.
    /// </summary>
    public abstract class AccessMarkAttribute : Attribute
    {
        protected AccessMarkAttribute(string reason)
        {
            if (string.IsNullOrWhiteSpace(reason)) throw new ArgumentException("A mark needs a reason.", nameof(reason));
            Reason = reason;
        }

        public string Reason { get; }
    }

    /// <summary>Any signed-in caller. The action body or its service scopes the result.</summary>
    [AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, Inherited = true)]
    public sealed class SignedInAllowedAttribute : AccessMarkAttribute
    {
        public SignedInAllowedAttribute(string reason) : base(reason) { }
    }

    /// <summary>Any signed-in caller, and the action body MUST restrict to the caller's own tenant or membership.</summary>
    [AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, Inherited = true)]
    public sealed class OwnTenantAttribute : AccessMarkAttribute
    {
        public OwnTenantAttribute(string reason) : base(reason) { }
    }

    /// <summary>
    /// A shared code table: the standard read actions are open to any signed-in caller, the
    /// standard write actions need the SuperAdmin role, and anything else is refused.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, Inherited = true)]
    public sealed class CodeTableAttribute : AccessMarkAttribute
    {
        public CodeTableAttribute(string reason) : base(reason) { }
    }

    /// <summary>
    /// Only a service token carrying the claim svc = <see cref="Service"/>. Enforced only while
    /// ServiceAuth:Enabled is true; until then the route keeps its current access.
    /// </summary>
    [AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, Inherited = true)]
    public sealed class ServiceOnlyAttribute : AccessMarkAttribute
    {
        public const string ClaimType = "svc";

        /// <summary>A caller name no token can carry: the route refuses every caller once service tokens are on.</summary>
        public const string NoCaller = "-no-caller-";

        public ServiceOnlyAttribute(string service) : base("service-to-service: " + service) => Service = service;

        public string Service { get; }
    }
}
