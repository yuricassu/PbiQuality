using System.IO;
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
        var seen = Watch(vm);
        await vm.StartAsync();

        Assert.Equal("Instalando o PbiQuality 1.8.0…", seen[0].Title);
        Assert.All(seen.Where(s => s.IsBusy), s => Assert.Contains("Windows PowerShell", s.Explanation)); // from the beginning, and it stays
        Assert.Contains(vm.Screen.Items, i => i.Contains("só depois que você os liga"));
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
            Done,
            new("1.8.0", true, "1.8.0", ButtonOwner.Nobody), new("1.8.0", true, "1.9.0", ButtonOwner.This), First with { IsElevated = true },
        ];
        InstallResult[] results =
        [
            new(InstallOutcome.Installed), new(InstallOutcome.InstalledWithoutButton, Denied: true), new(InstallOutcome.AppOpen), new(InstallOutcome.Failed),
            new(InstallOutcome.ButtonOfAnother), new(InstallOutcome.AlreadyInstalling),
        ];
        var screens = all.Select(InstallScreens.Offer).Concat(results.Select(r => InstallScreens.After(r, Done, true))).ToList();
        Assert.Equal(screens.Count, screens.Select(s => s.Title).Distinct().Count());
        Assert.All(screens, s =>
        {
            Assert.NotEmpty(s.Message);
            Assert.NotNull(s.Primary);
        });
        Assert.Equal([InstallScreens.After(new(InstallOutcome.Failed), Done, true).Title],
            screens.Where(s => new[] { s.Primary, s.Secondary, s.Extra }.Any(b => b?.Action == InstallAction.UseWithoutInstalling)).Select(s => s.Title));
    }

    public static TheoryData<InstallFacts> NothingToInstall => new() { Done, Done with { Button = ButtonOwner.Nobody }, Done with { Button = ButtonOwner.Another },
        Done with { Installed = "1.9.0" }, First with { IsElevated = true }, Done with { Installed = "1.7.0", IsElevated = true } };

    [Theory]
    [MemberData(nameof(NothingToInstall), DisableDiscoveryEnumeration = true)]
    public Task In_the_other_situations_opening_the_file_changes_nothing(InstallFacts facts) => UiThread.Run(async () =>
    {
        var installer = new FakeInstaller { Facts = facts };
        var vm = new InstallViewModel(installer, false, _ => { });
        await vm.StartAsync();
        Assert.Empty(installer.Calls);
        Assert.Equal(InstallScreens.Offer(facts).Title, vm.Screen.Title);
        Assert.False(vm.Screen.IsBusy);
    });

    [Theory]
    [InlineData("1.7.0", "Atualizando o PbiQuality de 1.7.0 para 1.8.0…")]
    [InlineData(null, "Instalando o PbiQuality 1.8.0…")] // damaged
    public Task Updating_installs_at_once_too(string? installed, string title) => UiThread.Run(async () =>
    {
        var installer = new FakeInstaller { Facts = Done with { Installed = installed }, FactsAfter = Done };
        var vm = new InstallViewModel(installer, false, _ => { });
        var seen = Watch(vm);
        await vm.StartAsync();
        Assert.Equal(["install"], installer.Calls);
        Assert.Equal(title, seen[0].Title);
        Assert.All(seen, s => Assert.Null(s.Explanation)); // the button is already of this program
        Assert.Equal(ScreenTone.Success, vm.Screen.Tone);
        Assert.Contains(vm.Screen.Items, i => i.Contains("continuam guardados"));
        Assert.DoesNotContain(vm.Screen.Items, i => i.Contains("GitHub"));
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task The_button_of_another_account_is_a_question_at_the_end(bool takes) => UiThread.Run(async () =>
    {
        var installer = new FakeInstaller { Facts = First with { Button = ButtonOwner.Another }, FactsAfter = Done, Result = new(InstallOutcome.ButtonOfAnother, ClaudeOpen: true) };
        var vm = new InstallViewModel(installer, false, _ => { });
        var closed = false;
        vm.CloseRequested += () => closed = true;
        var seen = Watch(vm);
        await vm.StartAsync();

        Assert.All(seen, s => Assert.Null(s.Explanation)); // no permission is asked
        Assert.Equal(["install"], installer.Calls);
        Assert.Contains("na outra conta deixa de funcionar", vm.Screen.Warning);
        Assert.Contains("O Claude está aberto", vm.Screen.Warning);
        Assert.False(vm.Screen.IsPrimarySafe); // Enter does not take it
        Assert.Equal(("Usar o botão nesta conta", "Deixar como está"), (vm.Screen.Primary!.Text, vm.Screen.Secondary!.Text));

        await vm.RunCommand.ExecuteAsync((takes ? vm.Screen.Primary : vm.Screen.Secondary).Action);
        Assert.Equal(takes ? ["install", "register"] : ["install"], installer.Calls);
        Assert.Equal(!takes, closed);
    });

    [Fact]
    public void Taking_the_button_says_that_Windows_will_ask()
    {
        var facts = Done with { Button = ButtonOwner.Another };
        Assert.Contains("Windows PowerShell", InstallScreens.Installing(facts, isOnlyButton: true).Explanation);
        Assert.Null(InstallScreens.Installing(facts).Explanation);
        Assert.Null(InstallScreens.Installing(Done).Explanation);
    }

    [Fact]
    public Task With_the_installed_program_open_it_asks_to_close_and_tries_again() => UiThread.Run(async () =>
    {
        var installer = new FakeInstaller { Facts = Done with { Installed = "1.7.0" }, Result = new(InstallOutcome.AppOpen) };
        var vm = new InstallViewModel(installer, false, _ => { });
        await vm.StartAsync();
        Assert.Contains("Nada mudou", vm.Screen.Message);
        await vm.RunCommand.ExecuteAsync(vm.Screen.Primary!.Action);
        Assert.Equal(["install", "install"], installer.Calls);
    });

    [Fact]
    public Task The_second_window_says_it_is_already_installing_and_looks_again() => UiThread.Run(async () =>
    {
        var installer = new FakeInstaller { Facts = First, FactsAfter = Done, Result = new(InstallOutcome.AlreadyInstalling) };
        var vm = new InstallViewModel(installer, false, _ => { });
        await vm.StartAsync();
        Assert.Contains("já está sendo instalado", vm.Screen.Title);
        await vm.RunCommand.ExecuteAsync(vm.Screen.Primary!.Action);
        Assert.Equal(["install"], installer.Calls); // the other window has ended: there is nothing left to do
        Assert.Equal("O PbiQuality 1.8.0 já está instalado", vm.Screen.Title);
    });

    [Fact]
    public Task A_newer_version_that_arrived_meanwhile_gets_the_screen_of_always() => UiThread.Run(async () =>
    {
        var installer = new FakeInstaller { Facts = First, FactsAfter = Done with { Installed = "1.9.0" }, Result = new(InstallOutcome.NewerInstalled) };
        var vm = new InstallViewModel(installer, false, _ => { });
        await vm.StartAsync();
        Assert.Equal("Já existe uma versão mais nova", vm.Screen.Title);
    });

    private static List<InstallScreen> Watch(InstallViewModel vm)
    {
        var seen = new List<InstallScreen>();
        vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(vm.Screen)) seen.Add(vm.Screen); };
        return seen;
    }

    [Theory]
    [InlineData(ButtonOwner.Another, false)]
    [InlineData(ButtonOwner.Unknown, false)]
    [InlineData(ButtonOwner.Nobody, true)]
    public void Taking_the_button_of_another_account_is_told_before_and_Enter_does_not_do_it(ButtonOwner button, bool isFree)
    {
        var screen = InstallScreens.Offer(Done with { Button = button });
        Assert.Equal(InstallAction.RegisterButton, screen.Primary!.Action);
        Assert.Equal((isFree, isFree), (screen.IsPrimarySafe, screen.Warning is null));
    }

    [Fact]
    public void A_button_that_could_not_be_read_is_not_said_to_be_missing_nor_of_another()
    {
        var offer = InstallScreens.Offer(Done with { Button = ButtonOwner.Unknown });
        Assert.Equal("O botão do Power BI não pôde ser lido", offer.Title);
        Assert.DoesNotContain("não está registrado", offer.Message);

        var after = InstallScreens.After(new(InstallOutcome.ButtonUnknown), Done with { Button = ButtonOwner.Unknown }, false);
        Assert.Contains("Não foi possível ler o botão", after.Warning);
        Assert.False(after.IsPrimarySafe);
        Assert.Null(InstallScreens.Installing(First with { Button = ButtonOwner.Unknown }).Explanation); // no permission is asked
        Assert.NotNull(InstallScreens.Installing(Done with { Button = ButtonOwner.Unknown }, isOnlyButton: true).Explanation);

        var removed = InstallScreens.AfterRemoval(new(RemoveOutcome.Removed, [], ButtonUnread: true), false, ButtonOwner.This).Message;
        Assert.Contains("não pôde ser lido e ficou", removed);
        Assert.DoesNotContain("botão some", removed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task While_another_window_works_this_one_says_so_and_offers_nothing_else(bool removing) => UiThread.Run(async () =>
    {
        var installer = new FakeInstaller { Facts = Done with { Button = ButtonOwner.Nobody }, IsBusyElsewhere = true }; // waiting for the permission
        var vm = new InstallViewModel(installer, removing, _ => { });
        await vm.StartAsync();
        Assert.Contains("já está sendo instalado", vm.Screen.Title);
        Assert.Empty(installer.Calls);

        installer.IsBusyElsewhere = false;
        await vm.RunCommand.ExecuteAsync(vm.Screen.Primary!.Action);
        Assert.Equal(removing ? "Remover o PbiQuality" : "Falta o botão no Power BI", vm.Screen.Title);
    });

    [Fact]
    public void A_program_that_is_gone_can_be_installed_again()
    {
        var screen = InstallScreens.After(new(InstallOutcome.ProgramGone), First, true);
        Assert.Contains("não está mais instalado", screen.Title);
        Assert.Equal(InstallAction.Install, screen.Primary!.Action);
    }

    [Fact]
    public void An_authorization_of_Claude_that_stayed_asks_to_be_deleted_before_installing_again()
    {
        var screen = InstallScreens.AfterRemoval(new(RemoveOutcome.Removed, [@"C:\x\claude"], ClaudeLeft: true), false, ButtonOwner.This);
        Assert.Equal(ScreenTone.Warning, screen.Tone);
        Assert.Contains("A autorização do Claude ficou neste computador", screen.Warning);
        Assert.Contains("antes de instalar de novo", screen.Warning);
        Assert.Contains(@"C:\x\claude", screen.Warning);
        Assert.DoesNotContain("foi apagada", screen.Message);
    }

    /// <summary>The InfoBar says nothing by itself: a live text beside it has the same content.</summary>
    [Fact]
    public void Every_warning_of_the_window_is_announced()
    {
        var folder = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(folder, "global.json"))) folder = Path.GetDirectoryName(folder)!;
        var xaml = System.Xml.Linq.XDocument.Load(Path.Combine(folder, "src", "PbiQuality.App", "Views", "InstallWindow.xaml"));
        string? PathOf(System.Xml.Linq.XElement e, string property) => e.Attribute(property)?.Value.Trim('{', '}').Split(' ', ',')[1];
        var bars = xaml.Descendants().Where(e => e.Name.LocalName == "InfoBar").Select(e => PathOf(e, "Message")).ToList();
        var live = xaml.Descendants().Where(e => e.Name.LocalName == "TextBlock" && e.Attribute("TargetUpdated") is not null
            && e.Attribute("AutomationProperties.LiveSetting") is not null && e.Attribute("Text")!.Value.Contains("NotifyOnTargetUpdated=True")).Select(e => PathOf(e, "Text")).ToList();
        Assert.Equal(2, bars.Count);
        Assert.Empty(bars.Except(live));
        Assert.Contains("Screen.Explanation", live);
    }

    [Fact]
    public void A_failure_only_says_the_old_version_works_when_it_is_there()
    {
        var failed = new InstallResult(InstallOutcome.Failed, Detail: "disco cheio");
        Assert.StartsWith("O PbiQuality 1.7.0 está instalado", InstallScreens.After(failed, Done with { Installed = "1.7.0" }, hadProgram: true).Message);
        Assert.StartsWith("O PbiQuality 1.8.0 está instalado", InstallScreens.After(failed, Done, hadProgram: false).Message); // it stopped after the copy
        Assert.Contains("parece estragado", InstallScreens.After(failed, Done with { Installed = null }, hadProgram: true).Message);
        Assert.DoesNotContain("está instalado", InstallScreens.After(failed, First, hadProgram: true).Message);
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
        Assert.Equal(InstallAction.RegisterButton, vm.Screen.Primary!.Action);

        await vm.RunCommand.ExecuteAsync(vm.Screen.Extra!.Action);
        Assert.Equal("instruções", copied);
        Assert.Equal("Instruções copiadas.", vm.Notice);

        await vm.RunCommand.ExecuteAsync(vm.Screen.Primary.Action);
        Assert.Equal(["install", "register"], installer.Calls);
        Assert.Null(vm.Notice);
    });

    [Fact]
    public Task When_it_cannot_install_it_can_still_be_used() => UiThread.Run(async () =>
    {
        var installer = new FakeInstaller { Facts = First, Result = new(InstallOutcome.Failed, Detail: "disco cheio") };
        var vm = new InstallViewModel(installer, false, _ => { });
        var used = false;
        vm.UseRequested += () => used = true;
        await vm.StartAsync();
        await vm.RunCommand.ExecuteAsync(vm.Screen.Secondary!.Action);
        Assert.True(used);
        Assert.Equal(["install"], installer.Calls);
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
        var vm = new InstallViewModel(new FakeInstaller { Facts = removing ? Done : First, Error = new InvalidOperationException("inesperado") }, removing, _ => { });
        await vm.StartAsync();
        if (removing) await vm.RunCommand.ExecuteAsync(InstallAction.Remove);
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

    [Fact]
    public void What_is_kept_of_Claude_is_told_before_and_after()
    {
        var data = new StoredData(0, 0, 0, 0, 0, HasClaudeBlocked: true, HasClaudeAuthorization: true);
        Assert.Equal("Apagar também os meus dados: lista dos relatórios em que o Claude não liga", InstallScreens.OfferRemoval(data, ButtonOwner.This).DataChoice);
        Assert.Contains("autorização do Claude também sai", InstallScreens.OfferRemoval(data, ButtonOwner.This).Message);
        Assert.Contains("em que o Claude não liga também some", InstallScreens.ErasingWarning(data));
        Assert.Contains("autorização do Claude foi apagada", InstallScreens.AfterRemoval(new(RemoveOutcome.Removed, [], ClaudeForgotten: true), false, ButtonOwner.This).Message);

        var none = new StoredData(0, 0, 0, 0, 0, HasClaudeAuthorization: true); // it is not a choice
        Assert.Null(InstallScreens.OfferRemoval(none, ButtonOwner.This).DataChoice);
        Assert.DoesNotContain("autorização", InstallScreens.OfferRemoval(new(1, 0, 0, 0, 0), ButtonOwner.This).Message);
        Assert.DoesNotContain("autorização", InstallScreens.AfterRemoval(new(RemoveOutcome.Removed, []), false, ButtonOwner.This).Message);
    }

    private sealed class FakeInstaller : IInstaller
    {
        public required InstallFacts Facts { get; init; }
        public InstallFacts? FactsAfter { get; init; }
        public StoredData Data { get; init; } = new(0, 0, 0, 0, 0);
        public InstallResult Result { get; init; } = new(InstallOutcome.Installed);
        public RemoveResult Removal { get; init; } = new(RemoveOutcome.Removed, []);
        public Exception? Error { get; init; }
        public bool IsBusyElsewhere { get; set; }
        public Task<bool> IsBusyElsewhereAsync() => Task.FromResult(IsBusyElsewhere);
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
