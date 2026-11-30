using KSS.Dto;
using KSS.Entity;
using KSS.Helper.CustomAttribute;
using KSS.Service.IService;
using KSS.API.Controller;

namespace KSS.Api.Controller
{
    [PermissionGroup("Information")]
    public class AddressTranslationController : BaseController<AddressTranslation, AddressTranslationDto, AddressTranslationDto, AddressTranslationDto>
    {
        public AddressTranslationController(IAddressTranslationService service) : base(service) { }
    }
}
