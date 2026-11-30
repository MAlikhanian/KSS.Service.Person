using KSS.Api.Authorization;
using KSS.Dto;
using KSS.Entity;
using KSS.Service.IService;
using KSS.API.Controller;

namespace KSS.Api.Controller
{
    [CodeTable("shared code table: reads for any signed-in caller, writes SuperAdmin only")]
    public class EducationLevelTranslationController : BaseController<EducationLevelTranslation, EducationLevelTranslationDto, EducationLevelTranslationDto, EducationLevelTranslationDto>
    {
        public EducationLevelTranslationController(IEducationLevelTranslationService service) : base(service) { }
    }
}
