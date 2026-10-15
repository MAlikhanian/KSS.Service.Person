using System.ComponentModel.DataAnnotations;
using KSS.Dto;
using KSS.Helper;
using Xunit;

namespace KSS.Api.Tests
{
    public class NationalCodeTests
    {
        // Synthetic codes built only for these tests; none is a real person's.

        [Fact]
        public void Variants_of_a_code_with_no_leading_zero_is_the_code_alone()
        {
            Assert.Equal(new[] { "1234567890" }, NationalCode.Variants("1234567890"));
        }

        [Fact]
        public void Variants_of_a_code_with_one_leading_zero()
        {
            Assert.Equal(new[] { "0123456789", "123456789" }, NationalCode.Variants("0123456789"));
        }

        [Fact]
        public void Variants_of_a_code_with_several_leading_zeros()
        {
            Assert.Equal(
                new[] { "0001234567", "001234567", "01234567", "1234567" },
                NationalCode.Variants("0001234567"));
        }

        [Fact]
        public void Variants_of_all_zeros_except_the_last_digit()
        {
            var variants = NationalCode.Variants("0000000001");
            Assert.Equal(10, variants.Count);
            Assert.Equal("0000000001", variants[0]);
            Assert.Equal("1", variants[^1]);
        }

        [Fact]
        public void Variants_never_contain_an_empty_string()
        {
            var variants = NationalCode.Variants("0000000000");
            Assert.Equal(10, variants.Count);
            Assert.DoesNotContain(string.Empty, variants);
            Assert.Equal("0", variants[^1]);
        }

        [Theory]
        [InlineData("۱۲۳۴۵۶۷۸۹۰", "1234567890")]   // Persian digits
        [InlineData("١٢٣٤٥٦٧٨٩٠", "1234567890")]   // Arabic-Indic digits
        [InlineData(" 0123456789 ", "0123456789")] // surrounding whitespace
        [InlineData("۰12۳45678۹", "0123456789")]   // mixed
        public void Normalize_folds_digits_and_trims(string raw, string expected)
        {
            Assert.Equal(expected, NationalCode.Normalize(raw));
        }

        [Fact]
        public void Normalize_of_null_is_null()
        {
            Assert.Null(NationalCode.Normalize(null));
        }

        [Fact]
        public void CreateForCase_body_requires_every_field_but_father_name()
        {
            // An empty body is what the binder produces when every key is omitted.
            var results = new List<ValidationResult>();
            var body = new CreatePersonForCaseDto();
            System.ComponentModel.DataAnnotations.Validator.TryValidateObject(body, new ValidationContext(body), results, validateAllProperties: true);
            var failed = results.SelectMany(r => r.MemberNames).ToHashSet();

            foreach (var required in new[] { "NationalCode", "FirstName", "LastName", "DateOfBirth", "SexId", "LanguageId" })
                Assert.Contains(required, failed);
            Assert.DoesNotContain("FatherName", failed);
        }
    }
}
