using KSS.Dto;
using KSS.Entity;
using KSS.Helper;
using KSS.Repository.IRepository;
using KSS.Service.IService;
using Microsoft.Extensions.Logging;

namespace KSS.Service.Service
{
    /// <summary>
    /// The Person side of self sign-up. The caller (the Auth service) resolves first and then
    /// either links its new account to the person found, or creates one through
    /// AddWithTranslation. No schema of its own: the audit is structured log lines plus the
    /// person row's own UpdatedBy/UpdatedAt.
    /// </summary>
    public class SignupPersonService : ISignupPersonService
    {
        private readonly IPersonRepository _personRepository;
        private readonly ILogger<SignupPersonService> _logger;

        public SignupPersonService(IPersonRepository personRepository, ILogger<SignupPersonService> logger)
        {
            _personRepository = personRepository;
            _logger = logger;
        }

        public async Task<ResolveForSignupResultDto> ResolveAsync(ResolveForSignupRequestDto request)
        {
            // Both inputs are checked before anything is read.
            var code = NationalCode.Canonicalize(request.NationalId)
                ?? throw new BusinessRuleException("INVALID_NATIONAL_ID");
            var dateOfBirth = SignupRules.RequireDateOfBirth(request.DateOfBirth);

            // The code and its leading-zero-stripped forms: a person stored without her leading
            // zeros is the same person, never a reason to create a second one.
            var variants = NationalCode.Variants(code);
            var candidates = (await _personRepository.ToListAsync(p => variants.Contains(p.NationalId))).ToList();

            var result = new ResolveForSignupResultDto { NationalId = code };
            if (candidates.Count == 0)
            {
                result.Result = SignupResolveResult.NotFound;
            }
            else if (candidates.Count > 1)
            {
                // The same human stored twice: no automatic choice.
                result.Result = SignupResolveResult.Ambiguous;
            }
            else
            {
                var person = candidates[0];
                var stored = person.DateOfBirth.Date;
                if (stored == SignupRules.PlaceholderDateOfBirth)
                {
                    result.Result = SignupResolveResult.MatchPlaceholderDob;
                    result.PersonId = person.Id;
                }
                else if (stored == dateOfBirth)
                {
                    result.Result = SignupResolveResult.Match;
                    result.PersonId = person.Id;
                }
                else
                {
                    // No person id and no hint of which field differed.
                    result.Result = SignupResolveResult.Mismatch;
                }
            }

            _logger.LogInformation(
                "SignupResolve {Result} code={Code} candidates={Candidates} person={PersonId}",
                result.Result, SignupRules.Mask(code), candidates.Count, result.PersonId);
            return result;
        }

        public async Task<FillPlaceholderDobResultDto?> FillPlaceholderDobAsync(FillPlaceholderDobRequestDto request)
        {
            if (request.PersonId == Guid.Empty || request.UserId == Guid.Empty)
                throw new BusinessRuleException("VALIDATION_ERROR");
            var dateOfBirth = SignupRules.RequireDateOfBirth(request.DateOfBirth);

            var person = await _personRepository.SingleOrDefaultAsync(p => p.Id == request.PersonId);
            if (person == null)
            {
                _logger.LogWarning("SignupDobFill PERSON_NOT_FOUND person={PersonId} user={UserId}", request.PersonId, request.UserId);
                return null;
            }

            var old = person.DateOfBirth.Date;
            string outcome;
            if (old == dateOfBirth)
            {
                // A retry after a fill, or a real 1990-01-01 birth date: nothing to change.
                outcome = FillPlaceholderDobResult.AlreadyFilled;
            }
            else if (old != SignupRules.PlaceholderDateOfBirth)
            {
                // Someone recorded a real date after the lookup: it is never overwritten.
                outcome = FillPlaceholderDobResult.NotPlaceholder;
            }
            else
            {
                person.DateOfBirth = dateOfBirth;
                // The person filled her own record. UpdatedAt is set by the context on save.
                person.UpdatedBy = person.Id;
                _personRepository.Update(person, false);
                await _personRepository.SaveChangesAsync();
                outcome = FillPlaceholderDobResult.Filled;
            }

            if (outcome == FillPlaceholderDobResult.NotPlaceholder)
                _logger.LogWarning(
                    "SignupDobFill {Result} person={PersonId} user={UserId} old={Old:yyyy-MM-dd} requested={New:yyyy-MM-dd} at={At:o}",
                    outcome, person.Id, request.UserId, old, dateOfBirth, DateTime.UtcNow);
            else
                _logger.LogInformation(
                    "SignupDobFill {Result} person={PersonId} user={UserId} old={Old:yyyy-MM-dd} new={New:yyyy-MM-dd} at={At:o}",
                    outcome, person.Id, request.UserId, old, dateOfBirth, DateTime.UtcNow);

            return new FillPlaceholderDobResultDto { Result = outcome };
        }
    }
}
