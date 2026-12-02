using BrowserTests.Hosting;
using Microsoft.Playwright;

namespace BrowserTests;

/// <summary>
/// Regression test: a date and time chosen in the event form must stay in the field after the user
/// moves to the next field. An explicit <c>@bind:format</c> on the datetime-local inputs made the browser
/// client fail to parse the value and clear the field.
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
    public async Task NewEvent_PickDateTimeAndTab_KeepsTheValueAsync()
    {
        await using IBrowserContext context = await _fixture.NewContextAsync();
        IPage page = await context.NewPageAsync();
        await _fixture.SignInAsync(page, BrowserApiFactory.OwnerEmail, BrowserApiFactory.OwnerPassword);
        await page.GotoAsync(new Uri(new Uri(page.Url), "events/new").ToString());

        foreach ((string field, string value) in new[]
        {
            ("#event-start", "2026-12-05T10:30"),
            ("#event-end", "2026-12-05T16:00"),
            ("#event-setup", "2026-12-05T08:00"),
            ("#event-loadout", "2026-12-05T18:00"),
        })
        {
            await page.Locator(field).FillAsync(value);
            await page.Locator(field).PressAsync("Tab");
            await Assertions.Expect(page.Locator(field)).ToHaveValueAsync(value);
        }

        await Assertions.Expect(page.Locator("#event-start")).ToHaveValueAsync("2026-12-05T10:30");
    }
}
