using AutoMapper;
using KSS.Dto;
using KSS.Entity;
using KSS.Repository.IRepository;
using KSS.Service.IService;

namespace KSS.Service.Service
{
    public class AddressTranslationService : BaseService<AddressTranslation, AddressTranslationDto, AddressTranslationDto, AddressTranslationDto>, IAddressTranslationService
    {
        private readonly ITenantVisibility _tenant;
        private readonly Func<IReadOnlyList<AddressTranslation>, Task<Func<AddressTranslation, Guid?>>> Owner;

        public AddressTranslationService(IMapper mapper, IAddressTranslationRepository repository, ITenantVisibility tenant, IAddressRepository parents) : base(mapper, repository)
        {
            _tenant = tenant;
            // The row points at its parent Address; the parent carries the person id.
            Owner = TenantReadScope.ViaParent<AddressTranslation>(r => r.AddressId, async ids =>
                (await parents.ToListAsync(p => ids.Contains(p.Id))).ToDictionary(p => p.Id, p => p.PersonId));
        }

        // ─── Reads are limited to persons the caller may see by tenancy ───
        public override async Task<AddressTranslation> FindAsync(KSS.Helper.Model.Filter id) => (await TenantReadScope.OneAsync(_tenant, await base.FindAsync(id), Owner))!;
        public override async Task<AddressTranslation> SingleAsync(AddressTranslation filter) => (await TenantReadScope.OneAsync(_tenant, await base.SingleAsync(filter), Owner))!;
        public override async Task<IEnumerable<AddressTranslation>> ToListAsync() => await TenantReadScope.FilterAsync(_tenant, await base.ToListAsync(), Owner);
        public override async Task<IEnumerable<AddressTranslation>> ToListAsync(AddressTranslation filter) => await TenantReadScope.FilterAsync(_tenant, await base.ToListAsync(filter), Owner);
        public override async Task<IEnumerable<AddressTranslation>> ToListAsync(KSS.Helper.Model.Filter filter) => await TenantReadScope.FilterAsync(_tenant, await base.ToListAsync(filter), Owner);
    }
}
