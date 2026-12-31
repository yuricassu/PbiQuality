using PbiQuality.App.ViewModels;
using PbiQuality.Assist;

namespace PbiQuality.Tests.App;

/// <summary>The card "Claude": CA1 and CA4 on the screen, with a link that has no pipe.</summary>
public class ClaudeViewModelTests
{
    private static readonly DateTimeOffset At = new(new DateTime(2026, 12, 30, 10, 42, 0, DateTimeKind.Local));

    private static (ClaudeViewModel Card, FakeLink Link, List<ClaudeFocus> Focus) Card(string? file = "Vendas.pbix")
    {
        var link = new FakeLink();
        var card = new ClaudeViewModel(link, () => file);
        var focus = new List<ClaudeFocus>();
        card.FocusRequested += focus.Add;
        return (card, link, focus);
    }

    [Fact]
    public Task Turning_on_asks_first_with_the_focus_on_cancel() => UiThread.Run(async () =>
    {
        var (card, link, focus) = Card();
        Assert.Equal(("Desligado. O Claude não lê nada deste relatório.", true, false), (card.StateText, card.ShowTurnOn, card.ShowTurnOff));
        await card.AllowCommand.ExecuteAsync(null); // without the question there is no yes
        Assert.Equal(0, link.TurnedOn);

        card.AskCommand.Execute(null);
        Assert.Equal((true, "Deixar o Claude ler Vendas.pbix?", 0), (card.IsAsking, card.Question, link.TurnedOn));
        Assert.Equal([ClaudeFocus.Cancel], focus);
        card.CancelAskingCommand.Execute(null);
        Assert.Equal((false, false, 0), (card.IsAsking, card.IsOn, link.TurnedOn));

        card.AskCommand.Execute(null);
        await card.AllowCommand.ExecuteAsync(null);
        Assert.Equal((false, true, 1), (card.IsAsking, card.IsOn, link.TurnedOn));
        Assert.StartsWith("Ligado. Esperando o Claude", card.StateText);
        Assert.Equal(card.StateText, card.News);
        Assert.Equal("O Claude ainda não leu nada nesta sessão.", card.NothingReadText);
        Assert.Equal([ClaudeFocus.Cancel, ClaudeFocus.TurnOn, ClaudeFocus.Cancel, ClaudeFocus.TurnOff], focus);
    });

    [Fact]
    public Task The_extension_is_shown_until_Claude_connects() => UiThread.Run(() =>
    {
        var (link, shown) = (new FakeLink(), 0);
        var card = new ClaudeViewModel(link, () => null, () => shown++);
        Assert.Contains("PbiQuality.mcpb", card.FirstTimeText);
        card.ShowExtensionCommand.Execute(null);
        Assert.Equal((true, 1), (card.ShowsExtension, shown));
        link.Read(At, "Ler as medidas");
        Assert.Equal((null, false), (card.FirstTimeText, card.ShowsExtension));

        var broken = new ClaudeViewModel(new FakeLink(), () => null, () => throw new InvalidOperationException("sem o Explorer"));
        broken.ShowExtensionCommand.Execute(null);
        Assert.Equal(("Não foi possível abrir a pasta", "sem o Explorer"), (broken.ErrorTitle, broken.Error));

        var (notInstalled, _, _) = Card();
        Assert.False(notInstalled.ShowsExtension);
        Assert.Contains("precisa estar instalado", notInstalled.FirstTimeText);
        return Task.CompletedTask;
    });

    [Fact]
    public void The_lists_are_the_ones_of_the_answers_whole()
    {
        Assert.Same(SharedWithClaude.Goes, ClaudeViewModel.Goes);
        Assert.Same(SharedWithClaude.NeverGoes, ClaudeViewModel.NeverGoes);
    }

    [Fact]
    public Task What_was_read_is_there_the_newest_first_even_after_it_is_off() => UiThread.Run(async () =>
    {
        var (card, link, _) = Card();
        link.Read(At.AddMinutes(-2), "Ler o resumo do modelo");
        var first = card.Readings[0];
        var news = card.News;
        link.Read(At, "Ler as medidas");
        Assert.Equal("Claude conectado. Última leitura às 10:42.", card.StateText);
        Assert.Equal(["10:42, Ler as medidas", "10:40, Ler o resumo do modelo"], card.Readings.Select(r => r.AccessibleName));
        Assert.Same(first, card.Readings[1]);
        Assert.Equal(news, card.News); // each reading is not told

        await card.TurnOffCommand.ExecuteAsync(null);
        Assert.Equal((false, 2), (card.IsOn, card.Readings.Count));
        Assert.Equal("Desligado. O Claude não lê nada deste relatório. As propostas que já chegaram ficam.", card.News);
    });

    [Fact]
    public Task What_could_not_be_turned_on_says_why() => UiThread.Run(async () =>
    {
        var (card, link, focus) = Card(null);
        link.Problem = "Outra janela já usa este nome.";
        card.AskCommand.Execute(null);
        Assert.Equal("Deixar o Claude ler este relatório?", card.Question);
        await card.AllowCommand.ExecuteAsync(null);
        Assert.Equal((false, false, "Não foi possível ligar", "Outra janela já usa este nome."), (card.IsOn, card.IsAsking, card.ErrorTitle, card.Error));
        Assert.Equal(ClaudeFocus.TurnOn, focus[^1]);
        link.Throws = new InvalidOperationException("caiu");
        card.AskCommand.Execute(null);
        Assert.Null(card.Error);
        await card.AllowCommand.ExecuteAsync(null);
        Assert.Equal("Erro inesperado: caiu", card.Error);
        await card.TurnOffCommand.ExecuteAsync(null);
        Assert.Equal("Não foi possível desligar", card.ErrorTitle);
    });
}
