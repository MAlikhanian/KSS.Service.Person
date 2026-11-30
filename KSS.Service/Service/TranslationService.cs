using AutoMapper;
using KSS.Dto;
using KSS.Entity;
using KSS.Helper;
using KSS.Repository.IRepository;
using KSS.Service.IService;

namespace KSS.Service.Service
{
    public class TranslationService : BaseService<Translation, TranslationDto, TranslationDto, TranslationDto>, ITranslationService
    {
        private readonly ITranslationRepository _repository;
        private readonly ITenantVisibility _tenant;
        private static readonly Func<IReadOnlyList<Translation>, Task<Func<Translation, Guid?>>> Owner =
            TenantReadScope.Direct<Translation>(t => t.PersonId);

        public TranslationService(IMapper mapper, ITranslationRepository repository, ITenantVisibility tenant) : base(mapper, repository)
        {
            _repository = repository;
            _tenant = tenant;
        }

        // ─── Reads are limited to persons the caller may see by tenancy ───
        public override async Task<Translation> FindAsync(KSS.Helper.Model.Filter id) => (await TenantReadScope.OneAsync(_tenant, await base.FindAsync(id), Owner))!;
        public override async Task<Translation> SingleAsync(Translation filter) => (await TenantReadScope.OneAsync(_tenant, await base.SingleAsync(filter), Owner))!;
        public override async Task<IEnumerable<Translation>> ToListAsync() => await TenantReadScope.FilterAsync(_tenant, await base.ToListAsync(), Owner);
        public override async Task<IEnumerable<Translation>> ToListAsync(Translation filter) => await TenantReadScope.FilterAsync(_tenant, await base.ToListAsync(filter), Owner);
        public override async Task<IEnumerable<Translation>> ToListAsync(KSS.Helper.Model.Filter filter) => await TenantReadScope.FilterAsync(_tenant, await base.ToListAsync(filter), Owner);

        public override void UpdateDto(TranslationDto item, bool saveChanges = true)
        {
            // English (LanguageId == 10) is locked after the first insert.
            if (item.LanguageId == 10)
            {
                var existing = _repository.SingleOrDefault(
                    t => t.PersonId == item.PersonId && t.LanguageId == item.LanguageId);
                if (existing != null)
                    throw new BusinessRuleException("نام انگلیسی پس از ثبت قابل تغییر نیست");
            }

            base.UpdateDto(item, saveChanges);
        }
    }
}
