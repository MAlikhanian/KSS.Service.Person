namespace KSS.Service.Service
{
    /// <summary>Rules shared by the sign-up lookup, the sign-up create and the birth-date fill.</summary>
    public static class SignupRules
    {
        /// <summary>
        /// The birth date written when none was known (sign-up before this change, some imports).
        /// A stored value equal to it means "unknown": it never counts as a real date in a match.
        /// </summary>
        public static readonly DateTime PlaceholderDateOfBirth = new(1990, 1, 1);

        /// <summary>
        /// A birth date is a calendar date, present, and not in the future. A value carrying a
        /// time of day has been shifted by a time-zone offset on the way, so it is refused.
        /// Returns the date part, or throws VALIDATION_ERROR / INVALID_DATE_OF_BIRTH.
        /// </summary>
        public static DateTime RequireDateOfBirth(DateTime? value)
        {
            if (value is not DateTime dob)
                throw new KSS.Helper.BusinessRuleException("VALIDATION_ERROR");
            if (dob.TimeOfDay != TimeSpan.Zero || dob.Date > DateTime.UtcNow.Date)
                throw new KSS.Helper.BusinessRuleException("INVALID_DATE_OF_BIRTH");
            return dob.Date;
        }

        /// <summary>A national code for a log line: first three and last two digits only.</summary>
        public static string Mask(string? code) =>
            string.IsNullOrEmpty(code) || code.Length < 6 ? "•••" : code[..3] + "•••••" + code[^2..];
    }
}
