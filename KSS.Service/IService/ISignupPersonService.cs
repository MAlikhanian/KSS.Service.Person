using KSS.Dto;

namespace KSS.Service.IService
{
    /// <summary>
    /// The Person side of self sign-up: a read-only lookup that tells the caller whether to
    /// link the new account to an existing person or to create one, and the one write that
    /// may follow a link (replacing the placeholder birth date).
    /// </summary>
    public interface ISignupPersonService
    {
        /// <summary>Read only. Errors: INVALID_NATIONAL_ID, VALIDATION_ERROR, INVALID_DATE_OF_BIRTH.</summary>
        Task<ResolveForSignupResultDto> ResolveAsync(ResolveForSignupRequestDto request);

        /// <summary>
        /// Writes the birth date only while the stored one is the placeholder. Idempotent.
        /// Returns null when no such person exists. Errors: VALIDATION_ERROR, INVALID_DATE_OF_BIRTH.
        /// </summary>
        Task<FillPlaceholderDobResultDto?> FillPlaceholderDobAsync(FillPlaceholderDobRequestDto request);
    }
}
