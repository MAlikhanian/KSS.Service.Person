using AutoMapper;
using KSS.Dto;
using KSS.Entity;
using KSS.Helper;
using KSS.Repository.IRepository;
using KSS.Service.IService;

namespace KSS.Service.Service
{
    public class CompanyPersonService
        : BaseService<CompanyPerson, CompanyPersonViewDto, CompanyPersonInsertDto, CompanyPersonViewDto>, ICompanyPersonService
    {
        private readonly ICompanyPersonRepository _repository;

        public CompanyPersonService(IMapper mapper, ICompanyPersonRepository repository) : base(mapper, repository)
        {
            _repository = repository;
        }

        public async Task<CompanyPersonViewDto> AssignAsync(CompanyPersonInsertDto dto, Guid callerPersonId)
        {
            if (dto.CompanyId == Guid.Empty || dto.PersonId == Guid.Empty)
                throw new BusinessRuleException("شناسهٔ شرکت و شخص الزامی است.");

            var existing = await _repository.SingleOrDefaultAsync(
                cp => cp.CompanyId == dto.CompanyId && cp.PersonId == dto.PersonId);
            if (existing != null)
                return _mapper.Map<CompanyPersonViewDto>(existing);

            var entity = new CompanyPerson
            {
                CompanyId = dto.CompanyId,
                PersonId = dto.PersonId,
                CreatedBy = callerPersonId,
            };
            await _repository.AddAsync(entity);
            return _mapper.Map<CompanyPersonViewDto>(entity);
        }

        public async Task UnassignAsync(Guid companyId, Guid personId)
        {
            var existing = await _repository.SingleOrDefaultAsync(
                cp => cp.CompanyId == companyId && cp.PersonId == personId);
            if (existing == null) return;
            _repository.Remove(existing);
        }

        public async Task<List<Guid>> ListPersonIdsByCompanyAsync(Guid companyId)
        {
            var rows = await _repository.ToListAsync(cp => cp.CompanyId == companyId && cp.IsActive);
            return rows.Select(cp => cp.PersonId).Distinct().ToList();
        }

        public async Task<List<Guid>> ListCompanyIdsByPersonAsync(Guid personId)
        {
            var rows = await _repository.ToListAsync(cp => cp.PersonId == personId && cp.IsActive);
            return rows.Select(cp => cp.CompanyId).Distinct().ToList();
        }

        public async Task<bool> IsAssignedAsync(Guid companyId, Guid personId)
        {
            var count = await _repository.CountAsync(
                cp => cp.CompanyId == companyId && cp.PersonId == personId && cp.IsActive);
            return count > 0;
        }
    }
}
