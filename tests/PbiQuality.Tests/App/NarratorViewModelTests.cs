using PbiQuality.App.Services;
using PbiQuality.App.ViewModels;

namespace PbiQuality.Tests.App;

public class NarratorViewModelTests
{
    [Fact]
    public async Task Turns_on_and_off_and_shows_the_state()
    {
        var narrator = new FakeNarrator();
        var vm = new NarratorViewModel(narrator, narrator.Wait);
        Assert.Equal(("Ligar o Narrador", "O Narrador está desligado."), (vm.ButtonText, vm.StateText));

        await vm.ToggleCommand.ExecuteAsync(null);
        Assert.True(vm.IsOn);
        Assert.Equal(("Desligar o Narrador", "O Narrador está ligado."), (vm.ButtonText, vm.StateText));

        await vm.ToggleCommand.ExecuteAsync(null);
        Assert.False(vm.IsOn);
        Assert.Null(vm.Error);
        Assert.Equal((1, 1), (narrator.Starts, narrator.Stops));
    }

    [Theory]
    [InlineData(false, "ligar")]
    [InlineData(true, "desligar")]
    public async Task Says_what_to_do_when_nothing_happens(bool running, string verb)
    {
        var narrator = new FakeNarrator { IsRunning = running, Obeys = false };
        var vm = new NarratorViewModel(narrator, narrator.Wait);
        await vm.ToggleCommand.ExecuteAsync(null);
        Assert.Equal(running, vm.IsOn);
        Assert.StartsWith($"Não foi possível {verb} o Narrador", vm.Error);
        Assert.Contains("Ctrl+Win+Enter", vm.Error);
    }

    [Fact]
    public async Task Refused_by_windows_does_not_wait()
    {
        var narrator = new FakeNarrator { Refuses = true };
        var vm = new NarratorViewModel(narrator, narrator.Wait);
        await vm.ToggleCommand.ExecuteAsync(null);
        Assert.NotNull(vm.Error);
        Assert.Equal(0, narrator.Waits);
    }

    [Fact]
    public async Task Changed_outside_the_app_only_updates_the_button()
    {
        var narrator = new FakeNarrator { IsRunning = true };
        var vm = new NarratorViewModel(narrator, narrator.Wait);
        narrator.IsRunning = false; // closed with the shortcut: pressing the keys now would open it again

        await vm.ToggleCommand.ExecuteAsync(null);
        Assert.False(vm.IsOn);
        Assert.Equal((0, 0), (narrator.Starts, narrator.Stops));
    }

    [Fact]
    public async Task Refresh_follows_windows_and_clears_an_old_error()
    {
        var narrator = new FakeNarrator { Obeys = false };
        var vm = new NarratorViewModel(narrator, narrator.Wait);
        await vm.ToggleCommand.ExecuteAsync(null);
        vm.Refresh();
        Assert.NotNull(vm.Error); // nothing changed: the message stays

        narrator.IsRunning = true;
        vm.Refresh();
        Assert.True(vm.IsOn);
        Assert.Null(vm.Error);
    }

    /// <summary>Like Windows, it takes a moment to start or close.</summary>
    private sealed class FakeNarrator : INarrator
    {
        private bool? _next;
        public bool IsRunning { get; set; }
        public bool Obeys { get; init; } = true;
        public bool Refuses { get; init; }
        public int Starts, Stops, Waits;

        public bool Start() { Starts++; if (Obeys) _next = true; return !Refuses; }
        public bool Stop() { Stops++; if (Obeys) _next = false; return !Refuses; }

        public Task Wait()
        {
            if (++Waits % 2 == 0 && _next is { } next) IsRunning = next;
            return Task.CompletedTask;
        }
    }
}
