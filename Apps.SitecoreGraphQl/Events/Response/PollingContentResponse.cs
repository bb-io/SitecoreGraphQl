using Apps.SitecoreGraphQl.Models.Responses;
using Blackbird.Applications.Sdk.Common;
using Blackbird.Applications.SDK.Blueprints.Interfaces.CMS;
using Newtonsoft.Json;

namespace Apps.SitecoreGraphQl.Events.Response;

public class PollingContentResponse : BaseContentResponse, IDownloadContentInput
{
    [Display("Content ID"), JsonProperty("itemId")]
    public string ContentId { get; set; }

    public PollingContentResponse(ContentResponse content)
    {
        ContentId = content.Id;
        Name = content.Name;
        DisplayName = content.DisplayName;
        Path = content.Path;
        Version = content.Version;
        WorkflowInfo = content.WorkflowInfo;
        Language = content.Language;
    }
}
