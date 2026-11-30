using AutoMapper;
using KSS.Dto;
using KSS.Entity;
using KSS.Repository.IRepository;
using KSS.Service.IService;

namespace KSS.Service.Service
{
    public class EmploymentDocumentService : BaseService<EmploymentDocument, EmploymentDocumentListDto, EmploymentDocumentAddDto, EmploymentDocumentAddDto>, IEmploymentDocumentService
    {
        private readonly ITenantVisibility _tenant;
        private readonly Func<IReadOnlyList<EmploymentDocument>, Task<Func<EmploymentDocument, Guid?>>> Owner;

        public EmploymentDocumentService(IMapper mapper, IEmploymentDocumentRepository repository, ITenantVisibility tenant, IEmploymentRepository parents) : base(mapper, repository)
        {
            _tenant = tenant;
            // The row points at its parent Employment; the parent carries the person id.
            Owner = TenantReadScope.ViaParent<EmploymentDocument>(r => r.EmploymentId, async ids =>
                (await parents.ToListAsync(p => ids.Contains(p.Id))).ToDictionary(p => p.Id, p => p.PersonId));
        }

        // ─── Reads are limited to persons the caller may see by tenancy ───
        public override async Task<EmploymentDocument> FindAsync(KSS.Helper.Model.Filter id) => (await TenantReadScope.OneAsync(_tenant, await base.FindAsync(id), Owner))!;
        public override async Task<EmploymentDocument> SingleAsync(EmploymentDocument filter) => (await TenantReadScope.OneAsync(_tenant, await base.SingleAsync(filter), Owner))!;
        public override async Task<IEnumerable<EmploymentDocument>> ToListAsync() => await TenantReadScope.FilterAsync(_tenant, await base.ToListAsync(), Owner);
        public override async Task<IEnumerable<EmploymentDocument>> ToListAsync(EmploymentDocument filter) => await TenantReadScope.FilterAsync(_tenant, await base.ToListAsync(filter), Owner);
        public override async Task<IEnumerable<EmploymentDocument>> ToListAsync(KSS.Helper.Model.Filter filter) => await TenantReadScope.FilterAsync(_tenant, await base.ToListAsync(filter), Owner);
    }
}
