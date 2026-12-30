using PbiQuality.App.Installing;
using PbiQuality.App.ViewModels;

namespace PbiQuality.Tests.App;

public class InstallViewModelTests
{
    private static readonly InstallFacts First = new("1.8.0", false, null, ButtonOwner.Nobody);
    private static readonly InstallFacts Done = new("1.8.0", true, "1.8.0", ButtonOwner.This);

    [Fact]
    public Task The_first_time_installs_and_says_where_the_button_is() => UiThread.Run(async () =>
    {
        var installer = new FakeInstaller { Facts = First, FactsAfter = Done };
        var vm = new InstallViewModel(installer, false, _ => { });
        await vm.StartAsync();
        Assert.Equal("Instalar o PbiQuality 1.8.0", vm.Screen.Title);
        Assert.Contains(vm.Screen.Items, i => i.Contains("Windows PowerShell"));

        var busy = false;
        vm.PropertyChanged += (_, e) => busy |= e.PropertyName == nameof(vm.Screen) && vm.Screen.IsBusy;
        await vm.RunCommand.ExecuteAsync(vm.Screen.Primary!.Action);

        Assert.True(busy);
        Assert.False(vm.Screen.IsBusy);
        Assert.Equal(ScreenTone.Success, vm.Screen.Tone);
        Assert.Contains("Ferramentas externas", vm.Screen.Message);
        Assert.Equal(["install"], installer.Calls);
    });

    [Fact]
    public void Every_situation_has_its_own_title_text_and_buttons()
    {
        InstallFacts[] all =
        [
            First, new("1.8.0", true, "1.7.0", ButtonOwner.This), new("1.8.0", true, null, ButtonOwner.This), Done,
            new("1.8.0", true, "1.8.0", ButtonOwner.Nobody), new("1.8.0", true, "1.9.0", ButtonOwner.This), First with { IsElevated = true },
        ];
        InstallResult[] results =
        [
            new(InstallOutcome.Installed), new(InstallOutcome.InstalledWithoutButton, Denied: true), new(InstallOutcome.AppOpen), new(InstallOutcome.Failed),
        ];
        var screens = all.Select(InstallScreens.Offer).Concat(results.Select(r => InstallScreens.After(r, Done, true))).ToList();
        Assert.Equal(screens.Count, screens.Select(s => s.Title).Distinct().Count());
        Assert.All(screens, s =>
        {
            Assert.NotEmpty(s.Message);
            Assert.NotNull(s.Primary);
        });
    }

    [Fact]
    public void Updating_says_that_the_button_stays_and_asks_no_permission()
    {
        var screen = InstallScreens.Offer(new InstallFacts("1.8.0", true, "1.7.0", ButtonOwner.This));
        Assert.Equal("Atualizar o PbiQuality de 1.7.0 para 1.8.0", screen.Title);
        Assert.DoesNotContain(screen.Items, i => i.Contains("PowerShell"));
        Assert.Contains(screen.Items, i => i.Contains("sem pedir administrador"));
    }

    [Fact]
    public void Taking_the_button_of_another_account_is_told_before()
    {
        Assert.NotNull(InstallScreens.Offer(First with { Button = ButtonOwner.Another }).Warning);
        Assert.NotNull(InstallScreens.Offer(Done with { Button = ButtonOwner.Another }).Warning);
        Assert.Null(InstallScreens.Offer(First).Warning);
    }

    [Fact]
    public void A_failure_only_says_the_old_version_works_when_it_is_there()
    {
        var failed = new InstallResult(InstallOutcome.Failed, Detail: "disco cheio");
        Assert.Contains("continua instalada", InstallScreens.After(failed, Done, hadProgram: true).Message);
        Assert.DoesNotContain("continua instalada", InstallScreens.After(failed, First, hadProgram: true).Message);
        Assert.StartsWith("Nada foi instalado", InstallScreens.After(failed, First, hadProgram: false).Message);
        Assert.Equal("disco cheio", InstallScreens.After(failed, First, hadProgram: false).Detail);
    }

    [Fact]
    public Task Without_permission_the_instructions_can_be_copied() => UiThread.Run(async () =>
    {
        string? copied = null;
        var installer = new FakeInstaller { Facts = First, FactsAfter = Done, Result = new(InstallOutcome.InstalledWithoutButton, Denied: true) };
        var vm = new InstallViewModel(installer, false, t => copied = t);
        await vm.StartAsync();
        await vm.RunCommand.ExecuteAsync(InstallAction.Install);
        Assert.Equal(InstallAction.RegisterButton, vm.Screen.Primary!.Action);

        await vm.RunCommand.ExecuteAsync(vm.Screen.Extra!.Action);
        Assert.Equal("instruções", copied);
        Assert.Equal("Instruções copiadas.", vm.Notice);

        await vm.RunCommand.ExecuteAsync(vm.Screen.Primary.Action);
        Assert.Equal(["install", "register"], installer.Calls);
        Assert.Null(vm.Notice);
    });

    [Fact]
    public Task Using_without_installing_changes_nothing() => UiThread.Run(async () =>
    {
        var installer = new FakeInstaller { Facts = First };
        var vm = new InstallViewModel(installer, false, _ => { });
        var used = false;
        vm.UseRequested += () => used = true;
        await vm.StartAsync();
        await vm.RunCommand.ExecuteAsync(vm.Screen.Secondary!.Action);
        Assert.True(used);
        Assert.Empty(installer.Calls);
    });

    [Fact]
    public Task Removing_keeps_the_data_unless_the_box_is_marked() => UiThread.Run(async () =>
    {
        var installer = new FakeInstaller { Facts = Done, Data = new(28, 1, 5, 2, 0) };
        var vm = new InstallViewModel(installer, true, _ => { });
        await vm.StartAsync();
        Assert.Equal("Apagar também os meus dados: 28 backups, 1 relatório HTML, histórico de 5 modelos e achados ignorados de 2 modelos", vm.Screen.DataChoice);
        Assert.False(vm.EraseData);
        Assert.False(vm.Screen.IsPrimarySafe);
        Assert.Null(vm.ErasingWarning);

        vm.EraseData = true;
        Assert.Contains("backups", vm.ErasingWarning);
        vm.EraseData = false;
        await vm.RunCommand.ExecuteAsync(vm.Screen.Primary!.Action);

        Assert.Equal(["remove"], installer.Calls);
        Assert.True(vm.WasRemoved);
        Assert.Contains("Seus dados continuam guardados", vm.Screen.Message);
    });

    [Fact]
    public Task Refusing_the_permission_says_nothing_was_removed() => UiThread.Run(async () =>
    {
        var installer = new FakeInstaller { Facts = Done, Data = new(1, 0, 0, 0, 0), Removal = new(RemoveOutcome.Denied, []) };
        var vm = new InstallViewModel(installer, true, _ => { });
        await vm.StartAsync();
        vm.EraseData = true;
        await vm.RunCommand.ExecuteAsync(InstallAction.Remove);
        Assert.Equal(["remove+data"], installer.Calls);
        Assert.Equal("Nada foi removido", vm.Screen.Title);
        Assert.False(vm.WasRemoved);

        await vm.RunCommand.ExecuteAsync(vm.Screen.Primary!.Action);
        Assert.Equal("Remover o PbiQuality", vm.Screen.Title);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task An_error_nobody_foresaw_does_not_lock_the_window(bool removing) => UiThread.Run(async () =>
    {
        var vm = new InstallViewModel(new FakeInstaller { Facts = Done, Error = new InvalidOperationException("inesperado") }, removing, _ => { });
        await vm.StartAsync();
        await vm.RunCommand.ExecuteAsync(removing ? InstallAction.Remove : InstallAction.Install);
        Assert.False(vm.Screen.IsBusy);
        Assert.Equal((ScreenTone.Error, "inesperado"), (vm.Screen.Tone, vm.Screen.Detail));
        Assert.False(vm.WasRemoved);
    });

    [Fact]
    public Task Removing_as_administrator_is_refused_too() => UiThread.Run(async () =>
    {
        var vm = new InstallViewModel(new FakeInstaller { Facts = Done with { IsElevated = true } }, true, _ => { });
        await vm.StartAsync();
        Assert.Equal(InstallAction.Close, vm.Screen.Primary!.Action);
        Assert.Null(vm.Screen.Secondary);
    });

    [Theory]
    [InlineData(ButtonOwner.Another)]
    [InlineData(ButtonOwner.Nobody)]
    public void Without_a_button_to_remove_no_permission_is_announced(ButtonOwner button)
    {
        Assert.DoesNotContain("administrador", InstallScreens.OfferRemoval(new(1, 0, 0, 0, 0), button).Message);
        Assert.DoesNotContain("botão some", InstallScreens.AfterRemoval(new(RemoveOutcome.Removed, []), false, button).Message);
        Assert.Contains("administrador", InstallScreens.OfferRemoval(new(1, 0, 0, 0, 0), ButtonOwner.This).Message);
        Assert.Contains("botão some", InstallScreens.AfterRemoval(new(RemoveOutcome.Removed, []), false, ButtonOwner.This).Message);
    }

    [Fact]
    public void Folders_that_stayed_are_listed()
    {
        var screen = InstallScreens.AfterRemoval(new RemoveResult(RemoveOutcome.Removed, [@"C:\x\backups"]), erased: true, ButtonOwner.This);
        Assert.Contains(@"C:\x\backups", screen.Warning);
        Assert.DoesNotContain("continuam guardados", screen.Message);
    }

    [Fact]
    public void A_connection_with_GitHub_is_data_too()
    {
        var data = new StoredData(0, 0, 0, 0, 0, HasGitHub: true);
        Assert.Equal("Apagar também os meus dados: conta e ligações do GitHub", InstallScreens.OfferRemoval(data, ButtonOwner.This).DataChoice);
        Assert.Contains("sai da conta", InstallScreens.ErasingWarning(data));
        Assert.DoesNotContain("GitHub", InstallScreens.ErasingWarning(new(1, 0, 0, 0, 0)));

        var screen = InstallScreens.AfterRemoval(new RemoveResult(RemoveOutcome.Removed, [], AccountLeft: true), erased: true, ButtonOwner.This);
        Assert.Equal(ScreenTone.Warning, screen.Tone);
        Assert.Contains("Gerenciador de Credenciais", screen.Warning);
        Assert.Contains("a conta também continua", InstallScreens.AfterRemoval(new RemoveResult(RemoveOutcome.Removed, [], GitHubKept: true), erased: false, ButtonOwner.This).Message);
    }

    private sealed class FakeInstaller : IInstaller
    {
        public required InstallFacts Facts { get; init; }
        public InstallFacts? FactsAfter { get; init; }
        public StoredData Data { get; init; } = new(0, 0, 0, 0, 0);
        public InstallResult Result { get; init; } = new(InstallOutcome.Installed);
        public RemoveResult Removal { get; init; } = new(RemoveOutcome.Removed, []);
        public Exception? Error { get; init; }
        public List<string> Calls { get; } = [];

        public string SupportText => "instruções";
        public InstallFacts ReadFacts() => Calls.Count > 0 && FactsAfter is not null ? FactsAfter : Facts;
        public StoredData CountData() => Data;
        public void OpenInstalled() => Calls.Add("open");
        public Task<InstallResult> InstallAsync(IProgress<string> step) => Do("install", step, Result);
        public Task<InstallResult> RegisterButtonAsync(IProgress<string> step) => Do("register", step, Result);
        public Task<RemoveResult> RemoveAsync(bool eraseData, IProgress<string> step) => Do(eraseData ? "remove+data" : "remove", step, Removal);

        private async Task<T> Do<T>(string call, IProgress<string> step, T result)
        {
            step.Report("Copiando o programa…");
            await Task.Yield();
            if (Error is not null) throw Error;
            Calls.Add(call);
            return result;
        }
    }
}
