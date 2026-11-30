using AutoMapper;
using KSS.Dto;
using KSS.Entity;
using KSS.Repository.IRepository;
using KSS.Service.IService;

namespace KSS.Service.Service
{
    public class EducationDocumentService : BaseService<EducationDocument, EducationDocumentListDto, EducationDocumentAddDto, EducationDocumentAddDto>, IEducationDocumentService
    {
        private readonly ITenantVisibility _tenant;
        private readonly Func<IReadOnlyList<EducationDocument>, Task<Func<EducationDocument, Guid?>>> Owner;

        public EducationDocumentService(IMapper mapper, IEducationDocumentRepository repository, ITenantVisibility tenant, IEducationRepository parents) : base(mapper, repository)
        {
            _tenant = tenant;
            // The row points at its parent Education; the parent carries the person id.
            Owner = TenantReadScope.ViaParent<EducationDocument>(r => r.EducationId, async ids =>
                (await parents.ToListAsync(p => ids.Contains(p.Id))).ToDictionary(p => p.Id, p => p.PersonId));
        }

        // ─── Reads are limited to persons the caller may see by tenancy ───
        public override async Task<EducationDocument> FindAsync(KSS.Helper.Model.Filter id) => (await TenantReadScope.OneAsync(_tenant, await base.FindAsync(id), Owner))!;
        public override async Task<EducationDocument> SingleAsync(EducationDocument filter) => (await TenantReadScope.OneAsync(_tenant, await base.SingleAsync(filter), Owner))!;
        public override async Task<IEnumerable<EducationDocument>> ToListAsync() => await TenantReadScope.FilterAsync(_tenant, await base.ToListAsync(), Owner);
        public override async Task<IEnumerable<EducationDocument>> ToListAsync(EducationDocument filter) => await TenantReadScope.FilterAsync(_tenant, await base.ToListAsync(filter), Owner);
        public override async Task<IEnumerable<EducationDocument>> ToListAsync(KSS.Helper.Model.Filter filter) => await TenantReadScope.FilterAsync(_tenant, await base.ToListAsync(filter), Owner);
    }
}
