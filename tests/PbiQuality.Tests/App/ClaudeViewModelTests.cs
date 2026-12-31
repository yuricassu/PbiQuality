using System.IO;
using System.Windows.Data;
using PbiQuality.App.Services;
using PbiQuality.App.ViewModels;
using PbiQuality.Assist;

namespace PbiQuality.Tests.App;

/// <summary>"Conexão": CA1 to CA3 of phase 19, with a link that has no pipe.</summary>
public class ClaudeViewModelTests
{
    private const string File = @"C:\projeto\Vendas.pbix", Another = @"C:\projeto\Salarios.pbix";
    private static readonly DateTimeOffset At = new(new DateTime(2026, 12, 30, 10, 42, 0, DateTimeKind.Local));

    private sealed record Rig(ClaudeViewModel Page, FakeLink Link, FakeConsent Kept, List<ClaudeFocus> Focus)
    {
        public Task OpenAsync(string id = "a", string? path = File, string? name = null) => Page.OnModelReadAsync(id, name ?? Path.GetFileNameWithoutExtension(path), path);
    }

    private static Rig Window(FakeConsent? kept = null, bool isAllowed = false)
    {
        kept ??= new FakeConsent();
        if (isAllowed) kept.List = SharedWithClaude.List;
        var link = new FakeLink();
        var page = new ClaudeViewModel(link, kept, kept);
        var focus = new List<ClaudeFocus>();
        page.FocusRequested += () => focus.Add(page.TakeFocus()!.Value);
        return new(page, link, kept, focus);
    }

    private static async Task<Rig> OnAsync(FakeConsent? kept = null)
    {
        var rig = Window(kept, isAllowed: true);
        await rig.OpenAsync();
        Assert.True(rig.Page.IsOn);
        return rig;
    }

    // ---- CA1 ----

    [Fact]
    public Task Nothing_turns_on_before_the_yes_and_the_focus_is_on_cancel() => UiThread.Run(async () =>
    {
        var rig = Window();
        Assert.False(rig.Page.ShowTurnOn); // no report yet
        await rig.OpenAsync();
        Assert.Equal((false, true, false, false, null, "Autorizar…"), (rig.Page.IsOn, rig.Page.ShowTurnOn, rig.Page.ShowBlock, rig.Page.ShowForget, rig.Page.FooterText, rig.Page.TurnOnText));
        await rig.Page.AllowCommand.ExecuteAsync(null); // without the question there is no yes
        await rig.Page.TurnOnCommand.ExecuteAsync(null);
        Assert.Equal((true, 0, null), (rig.Page.IsAsking, rig.Link.TurnedOn, rig.Kept.List));
        Assert.Equal([ClaudeFocus.Cancel], rig.Focus);
        rig.Page.CancelAskingCommand.Execute(null);
        Assert.Equal((false, false, null), (rig.Page.IsAsking, rig.Page.IsOn, rig.Kept.List));

        await rig.Page.TurnOnCommand.ExecuteAsync(null);
        await rig.Page.AllowCommand.ExecuteAsync(null);
        Assert.Equal((false, true, SharedWithClaude.List), (rig.Page.IsAsking, rig.Page.IsOn, rig.Kept.List));
        Assert.Equal(("O Claude pode ler este relatório", "O Claude pode ler Vendas"), (rig.Page.FooterText, rig.Page.FooterNews));
        Assert.Equal([ClaudeFocus.Cancel, ClaudeFocus.TurnOn, ClaudeFocus.Cancel, ClaudeFocus.TurnOff], rig.Focus);
    });

    [Fact]
    public Task A_yes_that_cannot_be_kept_turns_nothing_on() => UiThread.Run(async () =>
    {
        var rig = Window(new FakeConsent { Throws = new IOException("disco cheio") });
        await rig.OpenAsync();
        await rig.Page.TurnOnCommand.ExecuteAsync(null);
        await rig.Page.AllowCommand.ExecuteAsync(null);
        Assert.Equal((false, 0, "Não foi possível guardar a autorização", "disco cheio"), (rig.Page.IsOn, rig.Link.TurnedOn, rig.Page.ErrorTitle, rig.Page.Error));
    });

    [Theory]
    [InlineData(SharedWithClaude.List - 1)]
    [InlineData(SharedWithClaude.List + 1)] // of a newer PbiQuality
    public Task Another_list_is_not_this_one(int list) => UiThread.Run(async () =>
    {
        var rig = Window(new FakeConsent { List = list });
        await rig.OpenAsync();
        Assert.Equal((false, false, 0), (rig.Page.IsAllowed, rig.Page.IsOn, rig.Link.TurnedOn));
        Assert.Equal(list < SharedWithClaude.List, rig.Page.StateText.Contains("aumentou"));
        await rig.Page.TurnOnCommand.ExecuteAsync(null);
        Assert.True(rig.Page.IsAsking);
    });

    // ---- CA2 ----

    [Fact]
    public Task Each_report_turns_on_by_itself_and_another_one_has_its_own_readings() => UiThread.Run(async () =>
    {
        var rig = await OnAsync();
        Assert.Empty(rig.Focus); // nobody clicked
        rig.Link.Read(At, "Ler as medidas");
        var first = rig.Link.Report;
        var opening = rig.OpenAsync("b", Another);
        Assert.False(rig.Page.IsOn); // at once
        await opening;
        Assert.Equal((true, "O Claude pode ler Salarios"), (rig.Page.IsOn, rig.Page.FooterNews));
        Assert.NotSame(first, rig.Link.Report);
        rig.Link.Read(At.AddMinutes(1), "Ler o resumo do modelo");
        Assert.Equal(["10:43, Ler o resumo do modelo, Salarios", "10:42, Ler as medidas, Vendas"], rig.Page.Readings.Select(r => r.AccessibleName));

        var groups = new ListCollectionView(rig.Page.Readings) { GroupDescriptions = { new PropertyGroupDescription(nameof(ReadingRow.Report)) } };
        Assert.Equal(["Salarios", "Vendas"], groups.Groups.Cast<CollectionViewGroup>().Select(g => g.Name.ToString()));
        await rig.OpenAsync("c", Another); // the same name, and another reading
        rig.Link.Read(At.AddMinutes(2), "Ler as medidas");
        Assert.Equal(["Salarios", "Salarios", "Vendas"], groups.Groups.Cast<CollectionViewGroup>().Select(g => g.Name.ToString()));
    });

    [Fact]
    public Task Reading_the_same_model_again_leaves_it_on() => UiThread.Run(async () =>
    {
        var rig = await OnAsync();
        await rig.OpenAsync("a", null, "Vendas 2"); // "Salvar como"
        Assert.Equal((true, 1, "O Claude pode ler Vendas 2"), (rig.Page.IsOn, rig.Link.TurnedOn, rig.Page.FooterNews));
    });

    [Fact]
    public Task Coming_back_to_the_window_while_it_reads_does_not_stop_it_from_turning_on() => UiThread.Run(async () =>
    {
        var rig = Window(isAllowed: true);
        var opening = rig.OpenAsync();
        await Task.WhenAll(opening, rig.Page.CheckAsync(), rig.Page.CheckAsync());
        Assert.Equal((true, 1), (rig.Page.IsOn, rig.Link.TurnedOn));
    });

    // ---- CA3 ----

    [Fact]
    public Task Off_in_this_window_goes_on_with_any_report_and_not_in_the_others() => UiThread.Run(async () =>
    {
        var rig = await OnAsync();
        var other = await OnAsync(rig.Kept);
        await rig.Page.TurnOffCommand.ExecuteAsync(null);
        await rig.OpenAsync(); // "Ler de novo"
        Assert.False(rig.Page.IsOn);
        await rig.OpenAsync("b", Another);
        Assert.Equal((false, "Desligado nesta janela, até você fechá-la ou ligar de novo.", null), (rig.Page.IsOn, rig.Page.StateText, rig.Page.FooterText));
        await other.Page.CheckAsync();
        Assert.True(other.Page.IsOn && other.Link.MayRead!());

        await rig.Page.TurnOnCommand.ExecuteAsync(null); // allowed already: it does not ask again
        Assert.Equal((true, false), (rig.Page.IsOn, rig.Page.IsAsking));
    });

    [Fact]
    public Task Off_in_this_report_is_kept_and_reaches_the_other_window() => UiThread.Run(async () =>
    {
        var rig = await OnAsync();
        var other = await OnAsync(rig.Kept);
        await rig.Page.BlockCommand.ExecuteAsync(null);
        Assert.Equal((false, "Desligado sempre neste relatório.", false), (rig.Page.IsOn, rig.Page.StateText, rig.Page.ShowBlock));
        Assert.False(other.Link.MayRead!()); // before its next answer
        await rig.OpenAsync("b", Another);
        Assert.True(rig.Page.IsOn);
        await rig.OpenAsync("c");
        Assert.False(rig.Page.IsOn);
        await rig.OpenAsync("c", null, "Vendas 2"); // a copy of it, in the same window
        Assert.False(rig.Page.IsOn);
        await rig.OpenAsync("c", Another); // and when it is read once more
        await rig.OpenAsync("c", Another);
        Assert.False(rig.Page.IsOn);

        await rig.OpenAsync("d");
        await rig.Page.TurnOnCommand.ExecuteAsync(null);
        Assert.True(rig.Page.IsOn);
        Assert.Empty(rig.Kept.Blocked);
    });

    [Fact]
    public Task Without_the_path_the_name_of_a_blocked_one_is_enough() => UiThread.Run(async () =>
    {
        var rig = Window(new FakeConsent { Blocked = { File } }, isAllowed: true);
        await rig.OpenAsync(path: null, name: "Vendas");
        Assert.False(rig.Page.IsOn || rig.Page.BlockCommand.CanExecute(null));
        Assert.Contains("não sabemos se é este", rig.Page.StateText);
        Assert.Contains("salve o relatório", rig.Page.BlockHelp);
        await rig.Page.TurnOnCommand.ExecuteAsync(null); // the user knows
        Assert.True(rig.Page.IsOn && rig.Link.MayRead!());
        Assert.Single(rig.Kept.Blocked);
        await rig.OpenAsync(); // saved: now it is known that it is that one
        Assert.False(rig.Page.IsOn);
    });

    [Fact]
    public Task Stopping_for_good_turns_every_window_off() => UiThread.Run(async () =>
    {
        var rig = await OnAsync();
        var other = await OnAsync(rig.Kept);
        await rig.Page.ForgetCommand.ExecuteAsync(null);
        Assert.Equal((false, null, "Autorizar…"), (rig.Page.IsOn, rig.Kept.List, rig.Page.TurnOnText));
        Assert.False(other.Link.MayRead!());
        other.Link.Refuse();
        await UiThread.Until(() => !other.Page.IsAllowed);
        Assert.StartsWith("Desligado. O Claude não lê nada", other.Page.StateText);
        await rig.OpenAsync("b", Another);
        Assert.False(rig.Page.IsOn);

        var idle = await OnAsync(new FakeConsent()); // or when the user comes back to it
        idle.Kept.List = null;
        await idle.Page.CheckAsync();
        Assert.False(idle.Page.IsOn);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task What_cannot_be_kept_still_turns_this_window_off_and_says_so(bool always) => UiThread.Run(async () =>
    {
        var rig = await OnAsync();
        rig.Kept.Throws = new UnauthorizedAccessException("sem permissão");
        await (always ? rig.Page.ForgetCommand : rig.Page.BlockCommand).ExecuteAsync(null);
        Assert.StartsWith("Desligado só nesta janela", rig.Page.ErrorTitle);
        Assert.Equal("sem permissão", rig.Page.Error);
        await rig.OpenAsync();
        Assert.False(rig.Page.IsOn);
    });

    [Fact]
    public Task Off_here_and_then_always_says_the_one_that_is_kept() => UiThread.Run(async () =>
    {
        var rig = await OnAsync();
        await rig.Page.TurnOffCommand.ExecuteAsync(null);
        await rig.Page.BlockCommand.ExecuteAsync(null);
        Assert.Equal(("Desligado sempre neste relatório.", "Desligado sempre neste relatório."), (rig.Page.StateText, rig.Page.News));
    });

    /// <summary>What is asked before each answer is about the file of now, and not the one of when it turned on.</summary>
    [Fact]
    public Task After_saving_as_another_the_new_name_is_the_one_that_counts() => UiThread.Run(async () =>
    {
        var rig = await OnAsync();
        await rig.OpenAsync("a", null, "Vendas 2");
        Assert.True(rig.Link.MayRead!());
        rig.Kept.Block(@"C:\projeto\Vendas 2.pbix");
        Assert.False(rig.Link.MayRead!());
    });

    [Fact]
    public Task Turned_on_by_hand_without_the_path_still_obeys_when_the_path_is_known() => UiThread.Run(async () =>
    {
        var rig = Window(new FakeConsent { Blocked = { @"C:\outra\Vendas.pbix" } }, isAllowed: true);
        await rig.OpenAsync(path: null, name: "Vendas");
        await rig.Page.TurnOnCommand.ExecuteAsync(null);
        await rig.OpenAsync();
        Assert.True(rig.Page.IsOn);
        rig.Kept.Block(File);
        Assert.False(rig.Link.MayRead!());
    });

    [Fact]
    public Task Without_even_the_name_any_blocked_one_is_enough() => UiThread.Run(async () =>
    {
        var free = Window(isAllowed: true);
        await free.Page.OnModelReadAsync("a", null, File);
        Assert.True(free.Page.IsOn);

        var rig = Window(new FakeConsent { Blocked = { Another } }, isAllowed: true);
        await rig.Page.OnModelReadAsync("a", null, File); // the path may be of what was open before
        Assert.Equal((false, 0), (rig.Page.IsOn, rig.Link.TurnedOn));
        Assert.Contains("Não sabemos qual relatório", rig.Page.StateText);
        await rig.OpenAsync("a"); // read again, now with the title
        Assert.True(rig.Page.IsOn);
    });

    [Fact]
    public Task A_copy_of_one_blocked_by_its_name_is_blocked_too() => UiThread.Run(async () =>
    {
        var rig = Window(new FakeConsent { Blocked = { File } }, isAllowed: true);
        await rig.OpenAsync(path: null, name: "Vendas");
        await rig.OpenAsync(path: null, name: "Vendas 2");
        Assert.Equal((false, 0), (rig.Page.IsOn, rig.Link.TurnedOn));
        Assert.Contains("é uma cópia", rig.Page.StateText);
    });

    [Fact]
    public Task Without_the_title_for_a_moment_it_is_still_the_same_one() => UiThread.Run(async () =>
    {
        var rig = Window(new FakeConsent { Blocked = { File } }, isAllowed: true);
        await rig.OpenAsync();
        await rig.Page.OnModelReadAsync("a", null, File);
        await rig.OpenAsync();
        Assert.Equal("Desligado sempre neste relatório.", rig.Page.StateText);
        await rig.Page.OnModelReadAsync("a", null, File);
        await rig.OpenAsync("a", null, "Vendas 2");
        Assert.Contains("é uma cópia", rig.Page.StateText);
    });

    [Fact]
    public Task Leaving_the_report_while_it_turns_on_leaves_it_off() => UiThread.Run(async () =>
    {
        var link = new ClaudeLink((_, _) => new AssistServer(null!) { PipeName = $"pbiquality-teste-{Guid.NewGuid():N}" }, SynchronizationContext.Current!);
        var kept = new FakeConsent { List = SharedWithClaude.List };
        var page = new ClaudeViewModel(link, kept, kept);
        for (var wait = 0; wait < 12; wait++)
        {
            var opening = page.OnModelReadAsync("a" + wait, "Vendas", File);
            await Task.Delay(wait);
            page.Leave();
            await opening;
            Assert.False(page.IsOn);
        }
    });

    [Fact]
    public Task Another_report_opened_while_it_blocks_turns_on() => UiThread.Run(async () =>
    {
        var rig = await OnAsync();
        var blocking = rig.Page.BlockCommand.ExecuteAsync(null);
        await Task.WhenAll(blocking, rig.OpenAsync("b", Another));
        Assert.Equal((File, true), (Assert.Single(rig.Kept.Blocked), rig.Page.IsOn));
    });

    [Fact]
    public Task Without_a_report_on_the_screen_it_is_off_and_comes_back_with_it() => UiThread.Run(async () =>
    {
        var rig = await OnAsync();
        var mayRead = rig.Link.MayRead!;
        rig.Page.Leave();
        Assert.False(rig.Page.IsOn || mayRead());
        await rig.Page.CheckAsync();
        Assert.False(rig.Page.IsOn);
        await rig.Page.ComeBackAsync();
        Assert.True(rig.Page.IsOn);
    });

    [Fact]
    public Task The_question_stays_when_another_report_is_opened_and_the_yes_does_not_turn_on_a_blocked_one() => UiThread.Run(async () =>
    {
        var rig = Window(new FakeConsent { Blocked = { Another } });
        await rig.OpenAsync();
        await rig.Page.TurnOnCommand.ExecuteAsync(null);
        await rig.OpenAsync("b", Another);
        Assert.True(rig.Page.IsAsking);
        await rig.Page.AllowCommand.ExecuteAsync(null);
        Assert.Equal((true, false), (rig.Page.IsAllowed, rig.Page.IsOn));
    });

    [Fact]
    public Task Allowed_in_another_window_nobody_turned_this_one_off() => UiThread.Run(async () =>
    {
        var rig = Window();
        await rig.OpenAsync();
        rig.Kept.List = SharedWithClaude.List;
        await rig.Page.CheckAsync();
        Assert.Equal((false, "Ligar"), (rig.Page.IsOn, rig.Page.TurnOnText));
        Assert.StartsWith("Desligado. Clique em Ligar", rig.Page.StateText);
    });

    // ---- The rest ----

    [Fact]
    public void What_is_new_in_the_list_is_marked()
    {
        var lines = ClaudeViewModel.LinesOf(["o de antes", "o que entrou"], ["o que entrou"]);
        Assert.Equal(["o de antes", "Novo: o que entrou"], lines.Select(l => l.ToString()));
    }

    [Fact]
    public Task A_problem_of_before_goes_away_when_it_turns_on_by_itself() => UiThread.Run(async () =>
    {
        var rig = Window(isAllowed: true);
        rig.Link.Problem = "nome em uso";
        await rig.OpenAsync();
        Assert.NotNull(rig.Page.ErrorTitle);
        rig.Link.Problem = null;
        await rig.OpenAsync("b", Another);
        Assert.Equal((true, null, null), (rig.Page.IsOn, rig.Page.ErrorTitle, rig.Page.Error));
    });

    [Fact]
    public Task A_late_reading_of_the_report_of_before_goes_to_its_place() => UiThread.Run(async () =>
    {
        var rig = await OnAsync();
        var first = rig.Link.Report!;
        await rig.OpenAsync("b", Another);
        Assert.Equal("O Claude ainda não leu nada deste relatório.", rig.Page.NothingReadText);
        rig.Link.Read(At, "Ler as medidas");
        rig.Link.Readings = [.. rig.Link.Readings, new(At, "Ler os achados", first)];
        rig.Link.Read(At, "Ler o resumo do modelo");
        Assert.Equal(["Ler o resumo do modelo", "Ler as medidas", "Ler os achados"], rig.Page.Readings.Select(r => r.What));
    });

    [Fact]
    public Task The_extension_is_shown_until_Claude_connects() => UiThread.Run(() =>
    {
        var (link, kept, shown) = (new FakeLink(), new FakeConsent(), 0);
        var page = new ClaudeViewModel(link, kept, kept, () => shown++);
        Assert.Contains("PbiQuality.mcpb", page.FirstTimeText);
        page.ShowExtensionCommand.Execute(null);
        Assert.Equal((true, 1), (page.ShowsExtension, shown));
        link.Read(At, "Ler as medidas");
        Assert.Equal((null, false), (page.FirstTimeText, page.ShowsExtension));

        var broken = new ClaudeViewModel(new FakeLink(), kept, kept, () => throw new InvalidOperationException("sem o Explorer"));
        broken.ShowExtensionCommand.Execute(null);
        Assert.Equal(("Não foi possível abrir a pasta", "sem o Explorer"), (broken.ErrorTitle, broken.Error));

        var notInstalled = Window().Page;
        Assert.False(notInstalled.ShowsExtension);
        Assert.Contains("falta a extensão", notInstalled.FirstTimeText);
        return Task.CompletedTask;
    });

    [Fact]
    public void The_lists_are_the_ones_of_the_answers_whole()
    {
        Assert.Equal(SharedWithClaude.Goes, Window().Page.Goes.Select(l => l.Text));
        Assert.Same(SharedWithClaude.NeverGoes, ClaudeViewModel.NeverGoes);
    }

    [Fact]
    public Task What_was_read_is_there_the_newest_first_even_after_it_is_off() => UiThread.Run(async () =>
    {
        var rig = await OnAsync();
        rig.Link.Read(At.AddMinutes(-2), "Ler o resumo do modelo");
        var first = rig.Page.Readings[0];
        var news = rig.Page.News;
        rig.Link.Read(At, "Ler as medidas");
        Assert.Equal("Claude conectado a Vendas. Última leitura às 10:42.", rig.Page.StateText);
        Assert.Same(first, rig.Page.Readings[1]);
        Assert.StartsWith("Claude conectado", news);
        Assert.Equal(news, rig.Page.News); // each reading is not told

        await rig.Page.TurnOffCommand.ExecuteAsync(null);
        Assert.Equal((false, 2), (rig.Page.IsOn, rig.Page.Readings.Count));
        Assert.Equal("Desligado nesta janela, até você fechá-la ou ligar de novo. As propostas que já chegaram ficam.", rig.Page.News);
    });

    [Fact]
    public Task What_could_not_be_turned_on_says_why() => UiThread.Run(async () =>
    {
        var rig = Window(isAllowed: true);
        rig.Link.Problem = "Outra janela já usa este nome.";
        await rig.OpenAsync();
        Assert.Equal((false, true, "Não foi possível ligar", "Outra janela já usa este nome."), (rig.Page.IsOn, rig.Page.ShowTurnOn, rig.Page.ErrorTitle, rig.Page.Error));
        (rig.Link.Problem, rig.Link.Throws) = (null, new InvalidOperationException("caiu"));
        await rig.Page.TurnOnCommand.ExecuteAsync(null);
        Assert.Equal("Erro inesperado: caiu", rig.Page.Error);
        await rig.Page.TurnOffCommand.ExecuteAsync(null);
        Assert.Equal("Não foi possível desligar", rig.Page.ErrorTitle);
        rig.Link.Throws = null;
        await rig.Page.TurnOnCommand.ExecuteAsync(null);
        Assert.Equal((true, null), (rig.Page.IsOn, rig.Page.Error));
    });
}
