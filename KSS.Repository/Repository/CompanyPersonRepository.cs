using KSS.Entity;
using KSS.Repository.IRepository;
using PersonDbContext = KSS.Data.DbContexts.MainDbContext;

namespace KSS.Repository.Repository
{
    public class CompanyPersonRepository : BaseRepository<PersonDbContext, CompanyPerson>, ICompanyPersonRepository
    {
        public CompanyPersonRepository(PersonDbContext dbContext) : base(dbContext) { }
    }
}
