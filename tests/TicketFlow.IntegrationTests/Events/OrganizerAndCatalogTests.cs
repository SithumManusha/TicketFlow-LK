using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using TicketFlow.Domain.Constants;
using TicketFlow.IntegrationTests.Infrastructure;

namespace TicketFlow.IntegrationTests.Events;

/// <summary>
/// Becoming an organizer (apply + admin approval), managing an event end to end, and
/// what the public catalogue shows.
/// </summary>
[Collection(ApiCollection.Name)]
public class OrganizerAndCatalogTests
{
    // A valid 1x1 PNG image.
    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");

    private readonly TicketFlowApiFactory _factory;

    public OrganizerAndCatalogTests(TicketFlowApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task ApplyThenAdminApproves_UserGetsOrganizerRole_AndAnEmail()
    {
        var user = await _factory.CreateLoggedInClientAsync();
        var admin = await _factory.CreateLoggedInClientAsync(Roles.Admin);

        (await user.Client.PostAsJsonAsync("/api/organizers/apply", new { orgName = "UoM Drama Club", phone = "+94771234567" }))
            .StatusCode.Should().Be(HttpStatusCode.Created);
        (await user.Client.PostAsJsonAsync("/api/organizers/apply", new { orgName = "Again", phone = "+94771234567" }))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await user.Client.PostAsJsonAsync("/api/organizers/apply", new { orgName = "", phone = "" }))
            .StatusCode.Should().BeOneOf(HttpStatusCode.BadRequest, HttpStatusCode.Conflict);

        (await user.Client.GetAsync("/api/admin/organizer-requests")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var pending = await admin.Client.GetFromJsonAsync<List<RequestForTest>>("/api/admin/organizer-requests?status=Pending");
        pending.Should().Contain(r => r.UserId == user.UserId && r.OrgName == "UoM Drama Club");
        (await admin.Client.GetFromJsonAsync<List<RequestForTest>>("/api/admin/organizer-requests"))!.Should().NotBeEmpty();

        (await admin.Client.PostAsync($"/api/admin/organizer-requests/{user.UserId}/approve", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await admin.Client.PostAsync($"/api/admin/organizer-requests/{user.UserId}/approve", null)).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await admin.Client.PostAsJsonAsync($"/api/admin/organizer-requests/{user.UserId}/reject", new { reason = "late" }))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await admin.Client.PostAsync($"/api/admin/organizer-requests/{Guid.NewGuid()}/approve", null)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        _factory.Emails.To(user.Email).Should().Contain(e => e.Subject.Contains("approved"));
    }

    [Fact]
    public async Task AdminRejects_WithReason_AndEmailsTheUser()
    {
        var user = await _factory.CreateLoggedInClientAsync();
        var admin = await _factory.CreateLoggedInClientAsync(Roles.Admin);
        await user.Client.PostAsJsonAsync("/api/organizers/apply", new { orgName = "Shady Events", phone = "+94770000000" });

        (await admin.Client.PostAsJsonAsync($"/api/admin/organizer-requests/{user.UserId}/reject", new { reason = "" }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await admin.Client.PostAsJsonAsync($"/api/admin/organizer-requests/{user.UserId}/reject", new { reason = "Missing documents" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var rejected = await admin.Client.GetFromJsonAsync<List<RequestForTest>>("/api/admin/organizer-requests?status=Rejected");
        rejected.Should().Contain(r => r.UserId == user.UserId && r.RejectionReason == "Missing documents");
        _factory.Emails.To(user.Email).Should().Contain(e => e.Subject.Contains("not approved"));
    }

    [Fact]
    public async Task Organizer_ManagesAnEvent_EndToEnd_AndThePublicSeesOnlyWhatIsPublished()
    {
        var organizer = await _factory.CreateLoggedInClientAsync(Roles.Organizer);
        var stranger = await _factory.CreateLoggedInClientAsync(Roles.Organizer);
        var api = organizer.Client;
        var title = $"Matara Beach Party {Guid.NewGuid():N}"[..40];
        var start = DateTime.UtcNow.AddDays(45);

        // Create (Draft) + validation errors.
        var bad = await api.PostAsJsonAsync("/api/organizer/events", new { categoryId = 1, title = "ab", description = "", city = "", venue = "", startsAt = start, endsAt = start.AddHours(-1) });
        bad.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var unknownCategory = await api.PostAsJsonAsync("/api/organizer/events", new { categoryId = 999, title, description = "x", city = "Matara", venue = "Beach", startsAt = start, endsAt = start.AddHours(4) });
        unknownCategory.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var created = await api.PostAsJsonAsync("/api/organizer/events", new { categoryId = 1, title, description = "Sunset music", city = "Matara", venue = "Polhena Beach", startsAt = start, endsAt = start.AddHours(4) });
        created.StatusCode.Should().Be(HttpStatusCode.Created);
        created.Headers.Location.Should().NotBeNull();
        var evt = await created.Content.ReadFromJsonAsync<EventForTest>();
        var id = evt!.Id;

        // Drafts are invisible to the public and to other organizers.
        (await _factory.CreateClient().GetAsync($"/api/events/{id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await stranger.Client.GetAsync($"/api/organizer/events/{id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Publishing needs a ticket type.
        (await api.PostAsync($"/api/organizer/events/{id}/publish", null)).StatusCode.Should().Be(HttpStatusCode.Conflict);
        var general = await (await api.PostAsJsonAsync($"/api/organizer/events/{id}/ticket-types", new { name = "General", priceLkr = 2000, capacity = 100 }))
            .Content.ReadFromJsonAsync<TicketTypeForTest>();
        (await api.PostAsJsonAsync($"/api/organizer/events/{id}/ticket-types", new { name = "general", priceLkr = 1, capacity = 1 })).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await api.PostAsJsonAsync($"/api/organizer/events/{id}/ticket-types", new { name = "Bad", priceLkr = -1, capacity = 0 })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await api.PutAsJsonAsync($"/api/organizer/ticket-types/{general!.Id}", new { name = "General", priceLkr = 2500, capacity = 120 })).StatusCode.Should().Be(HttpStatusCode.OK);
        (await stranger.Client.PutAsJsonAsync($"/api/organizer/ticket-types/{general.Id}", new { name = "Hacked", priceLkr = 1, capacity = 1 })).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Edit details, upload an image (real PNG ok, fake rejected), publish.
        (await api.PutAsJsonAsync($"/api/organizer/events/{id}", new { categoryId = 1, title = title + "!", description = "Updated", city = "Matara", venue = "Polhena Beach", startsAt = start, endsAt = start.AddHours(5) }))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        (await UploadAsync(api, id, Png, "cover.png")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await UploadAsync(api, id, "not an image"u8.ToArray(), "fake.png")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await api.PostAsync($"/api/organizer/events/{id}/publish", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Staff: twice is fine, unknown email is 404.
        var staffEmail = (await _factory.CreateLoggedInClientAsync()).Email;
        (await api.PostAsJsonAsync($"/api/organizer/events/{id}/staff", new { email = staffEmail })).StatusCode.Should().Be(HttpStatusCode.OK);
        (await api.PostAsJsonAsync($"/api/organizer/events/{id}/staff", new { email = staffEmail })).StatusCode.Should().Be(HttpStatusCode.OK);
        (await api.PostAsJsonAsync($"/api/organizer/events/{id}/staff", new { email = "ghost@test.lk" })).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Lists.
        (await api.GetFromJsonAsync<List<EventForTest>>("/api/organizer/events"))!.Should().ContainSingle(e => e.Id == id && e.Status == "Published");

        // The public now finds it (search, city, category, paging) with the image and price.
        var publicDetail = await _factory.CreateClient().GetFromJsonAsync<PublicDetailForTest>($"/api/events/{id}");
        publicDetail!.ImageUrl.Should().StartWith("/uploads/events/");
        publicDetail.TicketTypes.Should().ContainSingle(t => t.PriceLkr == 2500 && t.Available == 120);
        var page = await _factory.CreateClient().GetFromJsonAsync<PageForTest>($"/api/events?search={Uri.EscapeDataString(title[..20])}&city=matara&categoryId=1&page=1&pageSize=5");
        page!.Items.Should().ContainSingle(e => e.Id == id);
        page.TotalCount.Should().Be(1);

        // Cancel: then no more edits, and it disappears from the public list.
        (await api.PostAsync($"/api/organizer/events/{id}/cancel", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await api.PostAsync($"/api/organizer/events/{id}/cancel", null)).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await api.PostAsJsonAsync($"/api/organizer/events/{id}/ticket-types", new { name = "VIP", priceLkr = 1, capacity = 1 })).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await _factory.CreateClient().GetAsync($"/api/events/{id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Attendee_CannotUseOrganizerEndpoints()
    {
        var attendee = await _factory.CreateLoggedInClientAsync();

        (await attendee.Client.GetAsync("/api/organizer/events")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task PublicEndpoints_PingCategoriesAndSearchPaging()
    {
        var client = _factory.CreateClient();

        (await client.GetAsync("/api/ping")).StatusCode.Should().Be(HttpStatusCode.OK);
        var categories = await client.GetFromJsonAsync<List<CategoryForTest>>("/api/categories");
        categories!.Select(c => c.Name).Should().BeInAscendingOrder().And.Contain(new[] { "Music", "Sports" });

        // Page size is clamped to 1..50 and page to >= 1.
        var page = await client.GetFromJsonAsync<PageForTest>("/api/events?page=0&pageSize=500&from=2000-01-01T00:00:00Z&to=2100-01-01T00:00:00Z");
        page!.Page.Should().Be(1);
        page.PageSize.Should().Be(50);

        // A search with SQL wildcard characters is matched literally.
        (await client.GetFromJsonAsync<PageForTest>("/api/events?search=%25_%5C"))!.TotalCount.Should().Be(0);
        (await client.GetAsync($"/api/events/{Guid.NewGuid()}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    private static Task<HttpResponseMessage> UploadAsync(HttpClient client, Guid eventId, byte[] bytes, string fileName)
    {
        var content = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        content.Add(file, "File", fileName);
        return client.PostAsync($"/api/organizer/events/{eventId}/image", content);
    }

    private sealed record RequestForTest(Guid UserId, string OrgName, string Status, string? RejectionReason);
    private sealed record EventForTest(Guid Id, string Title, string Status);
    private sealed record TicketTypeForTest(Guid Id, string Name, decimal PriceLkr, int Available);
    private sealed record PublicDetailForTest(Guid Id, string? ImageUrl, List<TicketTypeForTest> TicketTypes);
    private sealed record PageForTest(List<EventForTest> Items, int Page, int PageSize, int TotalCount);
    private sealed record CategoryForTest(int Id, string Name);
}
