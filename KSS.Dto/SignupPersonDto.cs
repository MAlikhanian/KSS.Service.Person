namespace KSS.Dto
{
    /// <summary>Body of POST /Api/Person/ResolveForSignup. The code may be raw; the service canonicalises it.</summary>
    public class ResolveForSignupRequestDto
    {
        public string? NationalId { get; set; }

        /// <summary>A calendar date ("yyyy-MM-dd"); a value with a time of day is refused.</summary>
        public DateTime? DateOfBirth { get; set; }
    }

    /// <summary>The five outcomes of a sign-up lookup, serialised by name.</summary>
    public static class SignupResolveResult
    {
        public const string NotFound = "NotFound";
        public const string Match = "Match";
        public const string MatchPlaceholderDob = "MatchPlaceholderDob";
        public const string Mismatch = "Mismatch";
        public const string Ambiguous = "Ambiguous";
    }

    public class ResolveForSignupResultDto
    {
        public string Result { get; set; } = SignupResolveResult.NotFound;

        /// <summary>Set only for Match and MatchPlaceholderDob; never for Mismatch or Ambiguous.</summary>
        public Guid? PersonId { get; set; }

        /// <summary>The canonical national code, for the caller to use as the username.</summary>
        public string NationalId { get; set; } = string.Empty;
    }

    /// <summary>Body of POST /Api/Person/FillPlaceholderDob.</summary>
    public class FillPlaceholderDobRequestDto
    {
        public Guid PersonId { get; set; }

        public DateTime? DateOfBirth { get; set; }

        /// <summary>The account that was linked to the person; recorded in the audit line.</summary>
        public Guid UserId { get; set; }
    }

    public static class FillPlaceholderDobResult
    {
        public const string Filled = "Filled";
        public const string AlreadyFilled = "AlreadyFilled";
        public const string NotPlaceholder = "NotPlaceholder";
    }

    public class FillPlaceholderDobResultDto
    {
        public string Result { get; set; } = FillPlaceholderDobResult.NotPlaceholder;
    }
}
