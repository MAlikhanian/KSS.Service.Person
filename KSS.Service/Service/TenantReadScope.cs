using KSS.Service.IService;

namespace KSS.Service.Service
{
    /// <summary>
    /// Narrows rows that belong to a person down to the persons the caller may see by tenancy.
    /// An unrestricted caller (SuperAdmin, or a role with a global RoleAccess grant) keeps every
    /// row; a caller with no person id keeps none.
    /// </summary>
    public static class TenantReadScope
    {
        /// <param name="ownerOf">
        /// Builds, once per call, the lookup from a row to the person it belongs to (null when unknown,
        /// which drops the row). It may read the parent rows in one query.
        /// </param>
        public static async Task<List<T>> FilterAsync<T>(
            ITenantVisibility tenant, IEnumerable<T>? rows, Func<IReadOnlyList<T>, Task<Func<T, Guid?>>> ownerOf)
        {
            var list = rows?.Where(r => r != null).ToList() ?? new List<T>();
            if (list.Count == 0 || await tenant.IsUnrestrictedAsync()) return list;

            var visible = await tenant.VisiblePersonIdsAsync();
            if (visible.Count == 0) return new List<T>();

            var owner = await ownerOf(list);
            return list.Where(r => owner(r) is Guid personId && visible.Contains(personId)).ToList();
        }

        /// <summary>The single-row form: the row if visible, otherwise null.</summary>
        public static async Task<T?> OneAsync<T>(
            ITenantVisibility tenant, T? row, Func<IReadOnlyList<T>, Task<Func<T, Guid?>>> ownerOf) where T : class
        {
            if (row == null) return null;
            return (await FilterAsync(tenant, new[] { row }, ownerOf)).FirstOrDefault();
        }

        /// <summary>An owner lookup for rows that carry the person id themselves.</summary>
        public static Func<IReadOnlyList<T>, Task<Func<T, Guid?>>> Direct<T>(Func<T, Guid> personIdOf) =>
            _ => Task.FromResult<Func<T, Guid?>>(r => personIdOf(r));

        /// <summary>An owner lookup for rows that point at a parent row which carries the person id.</summary>
        public static Func<IReadOnlyList<T>, Task<Func<T, Guid?>>> ViaParent<T>(
            Func<T, Guid> parentIdOf, Func<IReadOnlyList<Guid>, Task<Dictionary<Guid, Guid>>> personIdsByParentId) =>
            async rows =>
            {
                var map = await personIdsByParentId(rows.Select(parentIdOf).Distinct().ToList());
                return r => map.TryGetValue(parentIdOf(r), out var personId) ? personId : null;
            };
    }
}
