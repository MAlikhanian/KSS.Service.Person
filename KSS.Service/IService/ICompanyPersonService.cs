using KSS.Dto;
using KSS.Entity;

namespace KSS.Service.IService
{
    public interface ICompanyPersonService : IBaseService<CompanyPerson, CompanyPersonViewDto, CompanyPersonInsertDto, CompanyPersonViewDto>
    {
        /// <summary>Assign a person to a company (idempotent — returns the existing row if already assigned).</summary>
        Task<CompanyPersonViewDto> AssignAsync(CompanyPersonInsertDto dto, Guid callerPersonId);

        /// <summary>Remove a person from a company. No-op if not assigned.</summary>
        Task UnassignAsync(Guid companyId, Guid personId);

        /// <summary>The person ids assigned to a company.</summary>
        Task<List<Guid>> ListPersonIdsByCompanyAsync(Guid companyId);

        /// <summary>The company ids a person is assigned to.</summary>
        Task<List<Guid>> ListCompanyIdsByPersonAsync(Guid personId);

        /// <summary>True if the person is assigned to the company.</summary>
        Task<bool> IsAssignedAsync(Guid companyId, Guid personId);
    }
}
