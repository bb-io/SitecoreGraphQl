using System.Reflection;
using System.Text.RegularExpressions;
using Apps.SitecoreGraphQl.Constants;
using Apps.SitecoreGraphQl.Events;
using Apps.SitecoreGraphQl.Events.Models;
using Apps.SitecoreGraphQl.Events.Response;
using Apps.SitecoreGraphQl.Models.Requests;
using Blackbird.Applications.SDK.Blueprints;
using Blackbird.Applications.SDK.Blueprints.Interfaces.CMS;
using Blackbird.Applications.Sdk.Common;
using Blackbird.Applications.Sdk.Common.Authentication;
using Blackbird.Applications.Sdk.Common.Invocation;
using Blackbird.Applications.Sdk.Common.Polling;
using Tests.SitecoreGraphQl.Base;

namespace Tests.SitecoreGraphQl.Events;

[TestClass]
public class MultiflightEventsTests
{
    private static InvocationContext CreateContext(FakeApiServer server) => new()
    {
        AuthenticationCredentialsProviders =
        [
            new AuthenticationCredentialsProvider(CredNames.ConnectionType, ConnectionTypes.SitecoreXp),
            new AuthenticationCredentialsProvider(CredNames.BaseUrl, server.Url),
            new AuthenticationCredentialsProvider(CredNames.IdentityServerUrl, server.Url),
            new AuthenticationCredentialsProvider(CredNames.ClientId, "client"),
            new AuthenticationCredentialsProvider(CredNames.ClientSecret, "secret")
        ]
    };

    private static IEnumerable<object[]> PollingEventMethods => typeof(ContentPollingList).Assembly.GetTypes()
        .SelectMany(type => type.GetMethods())
        .Where(method => method.GetCustomAttribute<PollingEventAttribute>() is not null)
        .Select(method => new object[] { method.DeclaringType!, method.Name });

    [TestMethod]
    [DynamicData(nameof(PollingEventMethods))]
    public void PollingEvent_StartsOneFlightPerItem(Type eventList, string methodName)
    {
        var method = eventList.GetMethod(methodName)!;
        var outputType = GetOutputType(method);

        Assert.IsNotNull(method.GetCustomAttribute<MultipleEventsAttribute>());
        Assert.IsTrue(outputType.IsGenericType && outputType.GetGenericTypeDefinition() == typeof(List<>), $"Output is {outputType.Name}");
    }

    [TestMethod]
    [DynamicData(nameof(PollingEventMethods))]
    public async Task PollingEvent_FirstPoll_OnlyStoresBaseline(Type eventList, string methodName)
    {
        using var server = new FakeApiServer(_ => "{}");
        var method = eventList.GetMethod(methodName)!;
        var arguments = method.GetParameters().Select(p => Activator.CreateInstance(p.ParameterType)).ToArray();

        dynamic poll = method.Invoke(Activator.CreateInstance(eventList, CreateContext(server)), arguments)!;
        var response = await poll;

        Assert.IsFalse((bool)response.FlyBird);
        Assert.IsNotNull((object?)response.Memory);
    }

    [TestMethod]
    public void BlueprintEvent_ReturnsSingleContentItems()
    {
        var method = typeof(ContentPollingList).GetMethod(nameof(ContentPollingList.OnContentCreatedOrUpdatedAsync))!;
        var blueprint = method.GetCustomAttributesData().Single(x => x.AttributeType == typeof(BlueprintEventDefinitionAttribute));

        Assert.AreEqual(BlueprintEvent.ContentCreatedOrUpdated, (BlueprintEvent)blueprint.ConstructorArguments.Single().Value!);
        Assert.IsTrue(typeof(IDownloadContentInput).IsAssignableFrom(GetOutputType(method).GetGenericArguments().Single()));
    }

    [TestMethod]
    public async Task OnContentCreatedOrUpdated_ReturnsEachLanguageOnceWithItsDetails()
    {
        using var server = CreateSearchServer("""
            {"data":{"search":{"totalCount":3,"results":[
                {"innerItem":{"itemId":"home","name":"Home","displayName":"Home page","path":"/sitecore/content/home","version":2,
                 "language":{"name":"en"},"workflow":{"workflow":{"workflowId":"workflow"},"workflowState":{"stateId":"draft"}}}},
                {"innerItem":{"itemId":"home","language":{"name":"en"}}},
                {"innerItem":{"itemId":"home","language":{"name":"fr"}}}
            ]}}}
            """);

        var response = await PollAsync(server);

        Assert.IsTrue(response.FlyBird);
        CollectionAssert.AreEqual(new[] { ("home", "en"), ("home", "fr") }, response.Result!.Select(item => (item.ContentId, item.Language.Name)).ToArray());

        var item = response.Result![0];
        Assert.AreEqual("Home", item.Name);
        Assert.AreEqual("Home page", item.DisplayName);
        Assert.AreEqual("/sitecore/content/home", item.Path);
        Assert.AreEqual(2, item.Version);
        Assert.AreEqual("workflow", item.WorkflowInfo.Workflow.WorkflowId);
        Assert.AreEqual("draft", item.WorkflowInfo.WorkflowState.WorkflowStateId);
    }

    [TestMethod]
    public async Task OnContentCreatedOrUpdated_ConsecutivePolls_DoNotShareASecond()
    {
        using var server = CreateSearchServer("""{"data":{"search":{"totalCount":0,"results":[]}}}""");

        var response = await PollAsync(server);

        var searchRequest = server.Requests.Last().Body;
        var searchedUntil = DateTime.Parse(Regex.Match(searchRequest, @"\[2026-01-01T10:00:00Z TO (\S+?Z)\]").Groups[1].Value).ToUniversalTime();
        var nextSearchFrom = DateTime.Parse($"{response.Memory!.LastPollingTime:yyyy-MM-ddTHH:mm:ssZ}").ToUniversalTime();

        Assert.IsFalse(response.FlyBird);
        Assert.AreEqual(TimeSpan.FromSeconds(1), nextSearchFrom - searchedUntil);
    }

    private static Type GetOutputType(MethodInfo method) =>
        method.ReturnType.GetGenericArguments().Single().GetGenericArguments().Last();

    private static FakeApiServer CreateSearchServer(string searchResponse) =>
        new(url => url.StartsWith("/connect/token") ? """{"access_token":"token"}""" : searchResponse);

    private static Task<PollingEventResponse<DateMemory, List<PollingContentResponse>>> PollAsync(FakeApiServer server) =>
        new ContentPollingList(CreateContext(server)).OnContentCreatedOrUpdatedAsync(
            new PollingEventRequest<DateMemory>
            {
                Memory = new DateMemory { LastPollingTime = new DateTime(2026, 1, 1, 10, 0, 0, 700, DateTimeKind.Utc) }
            },
            new SearchContentRequest { Language = "en" });
}
