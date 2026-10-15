using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace KSS.Entity
{
    /// <summary>
    /// Assigns a Person to a Company (the app tenant). Many-to-many: a person can
    /// belong to several companies. CompanyId is a value-only reference to the
    /// Company service (no cross-DB FK), like Employment.CompanyId.
    /// </summary>
    [Table("CompanyPerson", Schema = "dbo")]
    public class CompanyPerson
    {
        [Key]
        [DatabaseGenerated(DatabaseGeneratedOption.None)]
        public Guid Id { get; set; }

        // Tenant company (value-only reference to the Company service).
        public Guid CompanyId { get; set; }

        // Person assigned to the company.
        public Guid PersonId { get; set; }

        public Guid CreatedBy { get; set; }
        public DateTime CreatedAt { get; set; }
        public Guid? UpdatedBy { get; set; }
        public DateTime? UpdatedAt { get; set; }
        public Guid? DeletedBy { get; set; }
        public DateTime? DeletedAt { get; set; }
        public bool IsActive { get; set; } = true;
    }
}
