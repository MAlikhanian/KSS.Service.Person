namespace KSS.Dto
{
    /// <summary>
    /// The person shape returned by LookupByNationalCode and CreateForCase: identity,
    /// names in one language, birth date and sex. Nothing else from the profile.
    /// </summary>
    public class PersonForCaseDto
    {
        public Guid Id { get; set; }
        public string NationalCode { get; set; } = string.Empty;
        public string FirstName { get; set; } = string.Empty;
        public string LastName { get; set; } = string.Empty;
        public string? FatherName { get; set; }
        public DateTime DateOfBirth { get; set; }
        public byte SexId { get; set; }
    }
}
