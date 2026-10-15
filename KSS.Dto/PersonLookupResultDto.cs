using System.Text.Json.Serialization;

namespace KSS.Dto
{
    /// <summary>
    /// Reply of LookupByNationalCode. A miss is Found = false with Person = null and
    /// HTTP 200, not 404, so a caller can never mistake it for a missing route.
    /// </summary>
    public class PersonLookupResultDto
    {
        public bool Found { get; set; }
        public PersonForCaseDto? Person { get; set; }

        /// <summary>
        /// Set when more than one person holds the code. The controller turns it into
        /// 409 DUPLICATE_NATIONAL_ID rather than picking one; it is never serialised.
        /// </summary>
        [JsonIgnore]
        public bool Duplicate { get; set; }
    }
}
