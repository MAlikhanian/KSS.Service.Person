using System.ComponentModel.DataAnnotations;

namespace KSS.Dto
{
    /// <summary>
    /// Body of POST /Api/Person/CreateForCase. Every field except FatherName is required
    /// and nothing is defaulted: a missing value is a 400, never a guessed birth date or
    /// sex. The value types are nullable on purpose, so an omitted key arrives as null
    /// and fails [Required] instead of binding silently to 0 or 0001-01-01.
    /// </summary>
    public class CreatePersonForCaseDto
    {
        [Required]
        public string? NationalCode { get; set; }

        [Required]
        [MaxLength(50)]
        public string? FirstName { get; set; }

        [Required]
        [MaxLength(50)]
        public string? LastName { get; set; }

        [MaxLength(50)]
        public string? FatherName { get; set; }

        [Required]
        public DateTime? DateOfBirth { get; set; }

        [Required]
        [Range(1, 255)]
        public byte? SexId { get; set; }

        /// <summary>Language of the supplied names: 10 (English) or 12 (Persian).</summary>
        [Required]
        public short? LanguageId { get; set; }
    }
}
