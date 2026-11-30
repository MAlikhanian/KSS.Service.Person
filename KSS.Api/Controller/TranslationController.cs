using KSS.Dto;
using KSS.Entity;
using KSS.Helper.CustomAttribute;
using KSS.Service.IService;
using KSS.API.Controller;

namespace KSS.Api.Controller
{
    [PermissionGroup("Information")]
    public class TranslationController : BaseController<Translation, TranslationDto, TranslationDto, TranslationDto>
    {
        public TranslationController(ITranslationService service) : base(service) { }
    }
}
