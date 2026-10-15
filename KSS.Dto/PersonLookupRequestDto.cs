using System.ComponentModel.DataAnnotations;

namespace KSS.Dto
{
    /// <summary>
    /// Body of POST /Api/Person/LookupByNationalCode. The code travels in the body,
    /// never the URL, so it stays out of URLs and access logs.
    /// </summary>
    public class PersonLookupRequestDto
    {
        [Required]
        public string? NationalCode { get; set; }

        /// <summary>
        /// Preferred language for the returned names (default 12, Persian). When the
        /// person has no translation in it, any available translation is used.
        /// </summary>
        public short? LanguageId { get; set; }
    }
}
