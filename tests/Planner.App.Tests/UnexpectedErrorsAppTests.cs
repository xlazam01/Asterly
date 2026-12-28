using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Planner.App.ViewModels;
using Planner.Core;
using Planner.Core.Tests;
using Planner.Data;
using Planner.Engine;
using Planner.Weather;

namespace Planner.App.Tests;

/// <summary>#482 and #484: an error nobody foresaw is shown and logged, and the app keeps running.</summary>
public sealed class UnexpectedErrorsAppTests : IDisposable
{
    private readonly TestData _data = new();
    private readonly List<string> _shown = new();

    public UnexpectedErrorsAppTests() => UnexpectedErrors.Show = _shown.Add;

    public void Dispose()
    {
        UnexpectedErrors.Show = null;
        _data.Dispose();
    }

    private sealed class Broken : IWeatherSource
    {
        public Task<WeatherResult> GetAsync(Site site, CancellationToken cancellationToken = default) => throw new InvalidOperationException("odd answer");
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_command_that_fails_is_reported_and_can_run_again(bool beforeItsFirstAwait)
    {
        var command = new AsyncRelayCommand(async () =>
        {
            if (!beforeItsFirstAwait)
                await Task.Yield();
            throw new InvalidOperationException("it broke");
        });

        command.Execute(null);
        await Assert.ThrowsAsync<InvalidOperationException>(command.WaitAsync);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(new[] { UnexpectedErrors.Message }, _shown);
        Assert.True(command.CanExecute(null));
    }

    [Fact]
    public async Task Work_of_a_timer_that_fails_is_reported()
    {
        await UnexpectedErrors.GuardAsync("tick", () => throw new TaskCanceledException());

        Assert.Single(_shown);
    }

    [Fact]
    public async Task Where_nothing_can_show_an_error_it_is_not_swallowed()
    {
        UnexpectedErrors.Show = null;

        await Assert.ThrowsAsync<TaskCanceledException>(() => UnexpectedErrors.GuardAsync("tick", () => throw new TaskCanceledException()));
    }

    [Fact]
    public void Errors_that_keep_coming_pass_the_limit_and_single_ones_do_not()
    {
        var limit = new ErrorLimit(3, TimeSpan.FromSeconds(10));
        var now = TestData.Now;

        Assert.All(Enumerable.Range(0, 20), i => Assert.True(limit.Allows(now.AddSeconds(i * 5))));
        now = now.AddMinutes(10);
        Assert.Equal(new[] { true, true, true, false }, Enumerable.Range(0, 4).Select(_ => limit.Allows(now)));
    }

    [AvaloniaFact]
    public async Task A_forecast_source_that_breaks_is_not_available_and_the_night_is_still_planned()
    {
        var model = new MainViewModel(new PlanService(new Broken()), _data.Folder, _data.WriteCatalogue(), () => TestData.Now) { UseWeather = true };

        await model.RefreshAsync();

        Assert.NotNull(model.LastPlan);
        Assert.Null(model.ErrorMessage);
        Assert.Contains("unexpected error, InvalidOperationException", model.LastPlan!.Forecast!.Problem);
        Assert.Contains("InvalidOperationException", model.WeatherStatus);
    }

    [AvaloniaFact]
    public async Task A_plan_that_breaks_says_so_and_the_next_refresh_works()
    {
        var breakOnce = false;
        var model = new MainViewModel(new PlanService(), _data.Folder, _data.WriteCatalogue(), () =>
        {
            if (!breakOnce)
                return TestData.Now;
            breakOnce = false;
            throw new InvalidOperationException("no clock");
        });

        breakOnce = true;
        await model.RefreshAsync();
        Assert.StartsWith("The plan could not be made because of an unexpected error (InvalidOperationException).", model.ErrorMessage);
        Assert.Null(model.LastPlan);
        Assert.False(model.IsBusy);

        await model.RefreshAsync();
        Assert.Null(model.ErrorMessage);
        Assert.NotNull(model.LastPlan);
    }

    [AvaloniaFact]
    public async Task An_error_shown_in_the_window_is_in_the_diagnostics_and_leaves_the_plan()
    {
        var model = new MainViewModel(new PlanService(), _data.Folder, _data.WriteCatalogue(), () => TestData.Now);
        await model.RefreshAsync();

        model.ShowProblem(UnexpectedErrors.Message);

        Assert.NotNull(model.LastPlan);
        Assert.Contains(UnexpectedErrors.Message, model.DiagnosticsText());
        Assert.Contains("Log file: (none)", model.DiagnosticsText());   // no log is started in the tests
    }
}
