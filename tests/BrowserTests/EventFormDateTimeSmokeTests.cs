using System.Text.RegularExpressions;
using BrowserTests.Hosting;
using Microsoft.Playwright;
using PenguinPlank.Contracts.Markets;

namespace BrowserTests;

/// <summary>
/// Regression test: a date and time chosen in the event form must stay in the field after the user moves to
/// the next field, and must be the value that is saved. The datetime-local values once failed to reach the
/// form model, so the field was cleared or the saved event lost its times.
/// </summary>
[Collection(BrowserWorkflowTestGroup.Name)]
public sealed class EventFormDateTimeSmokeTests
{
    private readonly BrowserWorkflowFixture _fixture;

    public EventFormDateTimeSmokeTests(BrowserWorkflowFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task NewEvent_PickDateTimesAndSave_KeepsAndPersistsTheValuesAsync()
    {
        await using IBrowserContext context = await _fixture.NewContextAsync();
        IPage page = await context.NewPageAsync();
        await _fixture.SignInAsync(page, BrowserApiFactory.OwnerEmail, BrowserApiFactory.OwnerPassword);
        await page.GotoAsync($"{_fixture.BaseUrl}/events/new");

        await page.Locator("#event-name").FillAsync($"Browser date test {Guid.NewGuid():N}");
        await page.Locator("#event-venue").FillAsync("Hall");
        await Assertions.Expect(page.Locator("#event-timezone")).ToHaveValueAsync("America/Los_Angeles");
        await page.Locator("#event-timezone").SelectOptionAsync("America/Chicago");
        foreach ((string field, string value) in new[]
        {
            ("#event-start", "2031-06-07T10:30"),
            ("#event-end", "2031-06-07T16:00"),
            ("#event-setup", "2031-06-07T08:00"),
            ("#event-loadout", "2031-06-07T18:00"),
        })
        {
            await page.Locator(field).FillAsync(value);
            await page.Locator(field).PressAsync("Tab");
            await Assertions.Expect(page.Locator(field)).ToHaveValueAsync(value);
        }

        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Create event" }).ClickAsync();
        await page.WaitForURLAsync(new Regex(@"/events/[0-9a-f-]{36}$"));

        Guid eventId = Guid.Parse(page.Url[(page.Url.LastIndexOf('/') + 1)..]);
        EventResponse saved = await _fixture.Seed.GetEventAsync(eventId);
        Assert.Equal("America/Chicago", saved.Timezone);
        Assert.Equal(new DateTime(2031, 6, 7, 10, 30, 0), saved.Start);
        Assert.Equal(new DateTime(2031, 6, 7, 16, 0, 0), saved.End);
        Assert.Equal(new DateTime(2031, 6, 7, 8, 0, 0), saved.Setup);
        Assert.Equal(new DateTime(2031, 6, 7, 18, 0, 0), saved.LoadOut);
    }
}
