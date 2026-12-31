using PbiQuality.App.Services;
using PbiQuality.App.ViewModels;
using PbiQuality.Core;
using PbiQuality.Core.Proposals;
using PbiQuality.Tom;
using Wpf.Ui.Controls;

namespace PbiQuality.Tests.App;

/// <summary>CA8, CA15 and every state of the table of the plan (phase 18), with a review that is a list.</summary>
public class ProposalsViewModelTests
{
    private static Task NoWait(TimeSpan time, CancellationToken token) => token.IsCancellationRequested ? Task.FromCanceled(token) : Task.CompletedTask;

    private static ProposalsViewModel Page(FakeReview review, string mode = "Import", Func<TimeSpan, CancellationToken, Task>? wait = null)
    {
        var page = new ProposalsViewModel(review, wait ?? NoWait);
        page.SetModel(FakeReview.Model(mode));
        page.IsOpen = true;
        return page;
    }

    private static FakeReview With(params Proposal[] proposals)
    {
        var review = new FakeReview();
        review.Come(proposals);
        return review;
    }

    private static string[] Ids(ProposalsViewModel page) => [.. page.Rows.Select(r => r.Id)];

    // ---- The list, and what comes (CA15) ----

    [Fact]
    public void What_changes_numbers_comes_first_and_each_group_keeps_the_order_of_arrival()
    {
        var page = Page(With(FakeReview.Text("t1"), FakeReview.Dax("d1"), FakeReview.Text("t2"), FakeReview.Measure("m1")));
        Assert.Equal(["d1", "m1", "t1", "t2"], Ids(page));
        Assert.Equal([ProposalRow.CalculationGroup, ProposalRow.CalculationGroup, ProposalRow.TextGroup, ProposalRow.TextGroup], page.Rows.Select(r => r.Group));
    }

    [Fact]
    public Task Ten_that_come_change_neither_the_selection_nor_the_rows_that_were_there() => UiThread.Run(async () =>
    {
        var review = With(FakeReview.Dax("d1"), FakeReview.Text("t1"));
        var together = new TaskCompletionSource();
        var page = Page(review, wait: (time, token) => time == TimeSpan.FromSeconds(1) ? together.Task : NoWait(time, token));
        page.Selected = page.Rows[1];
        var (rows, detail) = (page.Rows.ToList(), page.Detail);
        var (resets, focus, news) = (0, new List<ProposalFocus>(), new List<string>());
        page.Rows.CollectionChanged += (_, e) => resets += e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Add ? 0 : 1;
        page.FocusRequested += focus.Add;
        page.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(page.News) && page.News.Length > 0) news.Add(page.News); };

        for (var i = 0; i < 10; i++) review.Come(i % 2 == 0 ? FakeReview.Dax($"d{i + 10}", $"Medida {i}") : FakeReview.Text($"t{i + 10}", $"Medida {i}"));

        Assert.Same(rows[1], page.Selected);
        Assert.Same(detail, page.Detail);
        Assert.Equal(12, page.WaitingCount);
        Assert.All(rows, r => Assert.Contains(r, page.Rows));
        Assert.Equal((0, 0), (resets, focus.Count));

        together.SetResult();
        await UiThread.Until(() => news.Count > 0);
        Assert.Equal(["12 propostas novas do Claude. 12 esperando."], news); // together with the two that were there when it opened
    });

    [Fact]
    public Task With_another_page_open_the_window_tells_what_came() => UiThread.Run(async () =>
    {
        var review = new FakeReview();
        var page = Page(review);
        page.IsOpen = false;
        review.Come(FakeReview.Dax("d1"));
        await UiThread.Until(() => page.WindowNews.Length > 0);
        Assert.Equal("1 proposta nova do Claude. 1 esperando.", page.WindowNews);
        Assert.Equal("", page.News);
        Assert.Null(page.Selected); // and nothing is opened, nor calculated
        Assert.Empty(review.Compared);
    });

    [Fact]
    public void Counter_footer_and_the_question_before_closing()
    {
        var review = new FakeReview();
        var page = Page(review);
        page.IsOpen = false;
        Assert.Equal((0, false, null, null, false), (page.WaitingCount, page.HasRows, page.FooterText, page.CloseQuestion, page.IsNeeded));
        Assert.Equal("Nada é gravado sem a sua confirmação.", page.Subtitle);
        review.Come(FakeReview.Dax("d1"));
        Assert.Equal((1, "Ver 1 proposta", "1 proposta esperando"), (page.WaitingCount, page.FooterText, page.WaitingText));
        Assert.Equal("Há 1 proposta do Claude esperando. Se fechar, ela se perde. Fechar mesmo assim?", page.CloseQuestion);
        review.Come(FakeReview.Text("t1"), FakeReview.Text("t2", "Custo"));
        Assert.Equal((3, "Ver 3 propostas", "3 propostas esperando"), (page.WaitingCount, page.FooterText, page.WaitingText));
        page.IsOpen = true;
        Assert.Null(page.FooterText); // it would lead to where the person already is
        page.IsOpen = false;
        Assert.Equal("Ver 3 propostas", page.FooterText);
        review.ReadAgain(p => p.Id == "t2" ? ProposalStatus.Outdated : p.Status);
        Assert.Equal((2, true), (page.WaitingCount, page.IsNeeded));
        Assert.Equal("2 esperando, 1 vencida. Nada é gravado sem a sua confirmação.", page.Subtitle);
    }

    [Fact]
    public void A_screen_reader_gets_what_each_row_is()
    {
        var page = Page(With(FakeReview.Dax("d1"), FakeReview.Text("t1"), FakeReview.Text("t2", property: ModelProperty.TableDescription)));
        Assert.Equal("Margem %, DAX novo, tabela Vendas, muda cálculo", page.Rows[0].AccessibleName);
        Assert.Equal("Receita, Descrição, tabela Vendas, \"Soma do valor das vendas.\", não marcada", page.Rows[1].AccessibleName);
        Assert.Equal("Vendas, Descrição, tabela, \"Soma do valor das vendas.\", não marcada", page.Rows[2].AccessibleName);
        page.Rows[1].IsMarked = true;
        Assert.Equal("Receita, Descrição, tabela Vendas, \"Soma do valor das vendas.\", marcada", page.Rows[1].AccessibleName);
    }

    // ---- One at a time, and what is on the screen (CA8) ----

    [Fact]
    public void Nothing_is_born_marked_and_what_changes_a_number_can_never_be()
    {
        var page = Page(With(FakeReview.Dax("d1"), FakeReview.Measure("m1"), FakeReview.Text("t1")));
        Assert.All(page.Rows, r => Assert.False(r.IsMarked));
        Assert.False(page.WriteMarkedCommand.CanExecute(null));
        foreach (var row in page.Rows)
        {
            page.Selected = row;
            page.ToggleMarkCommand.Execute(null); // the space bar
            row.IsMarked = true; // the mouse
        }
        Assert.Equal(["t1"], page.Rows.Where(r => r.IsMarked).Select(r => r.Id));
        Assert.Equal("1 de 1 marcado", page.MarkedText);
    }

    [Fact]
    public Task A_DAX_and_a_new_measure_are_written_alone_even_with_texts_marked() => UiThread.Run(async () =>
    {
        var review = With(FakeReview.Dax("d1"), FakeReview.Measure("m1"), FakeReview.Text("t1"));
        var page = Page(review);
        page.Rows[2].IsMarked = true;
        page.Selected = page.Rows[0];
        await page.WriteCommand.ExecuteAsync(null);
        await page.WriteCommand.ExecuteAsync(null); // now the new measure is open
        Assert.Equal(["write d1", "write m1"], review.Calls.Where(c => c.StartsWith("write") || c.StartsWith("texts")));
        Assert.True(page.Rows.Single().IsMarked); // still to write

        await page.WriteMarkedCommand.ExecuteAsync(null);
        Assert.Contains("texts t1", review.Calls);
    });

    [Fact]
    public Task What_is_written_is_the_one_on_the_screen() => UiThread.Run(async () =>
    {
        var review = With(FakeReview.Dax("d1"));
        var page = Page(review);
        var shown = page.Detail!.Shown;
        await page.WriteCommand.ExecuteAsync(null);
        Assert.Same(shown, review.Sent.Single().Single());
    });

    [Fact]
    public Task Another_revision_waits_until_the_user_asks_for_it() => UiThread.Run(async () =>
    {
        var review = With(FakeReview.Dax("d1"));
        var page = Page(review);
        var (row, detail, focus) = (page.Selected!, page.Detail, new List<ProposalFocus>());
        page.FocusRequested += focus.Add;

        review.Come(FakeReview.Dax("d1", after: "0", revision: 2));
        Assert.Same(detail, page.Detail);
        Assert.Equal("O Claude mandou outra versão desta proposta", page.Alert!.Title);
        Assert.Equal("O Claude mandou outra versão da proposta aberta.", page.News);
        Assert.Equal((true, "Tem outra versão"), (page.HasNewer, row.StateText));
        Assert.False(page.WriteCommand.CanExecute(null));
        Assert.False(page.RefuseCommand.CanExecute(null)); // it would refuse one that was not seen
        Assert.Empty(focus);

        page.ShowNewerCommand.Execute(null);
        Assert.Equal(2, page.Detail!.Shown.Revision);
        Assert.Equal("0", page.Detail.Values.Single().After);
        Assert.Null(page.Alert);
        Assert.Equal([ProposalFocus.Detail], focus);
        Assert.Same(row, page.Selected);
        await page.WriteCommand.ExecuteAsync(null);
        Assert.Equal(2, review.Sent.Single().Single().Revision);
    });

    [Fact]
    public Task One_that_comes_while_the_question_is_open_is_not_written() => UiThread.Run(async () =>
    {
        var review = With(FakeReview.Dax("d1"));
        var page = Page(review);
        review.WhileAsking = () => { review.Come(FakeReview.Dax("d1", after: "0", revision: 2)); return Task.CompletedTask; };
        await page.WriteCommand.ExecuteAsync(null);
        Assert.Empty(review.Sent);
        Assert.Equal("Nada foi gravado", page.Notice!.Title);
        Assert.True(page.HasNewer);
        Assert.Equal(1, page.Detail!.Shown.Revision);
    });

    [Fact]
    public Task Marked_texts_are_the_ones_that_were_seen_even_if_another_comes_during_the_question() => UiThread.Run(async () =>
    {
        var review = With(FakeReview.Text("t1"), FakeReview.Text("t2", "Custo"), FakeReview.Text("t3", "Lucro"));
        var page = Page(review);
        var seen = new List<Proposal>();
        foreach (var row in page.Rows)
        {
            row.IsMarked = true; // with the mouse, without choosing the row
            Assert.Same(row, page.Selected);
            seen.Add(page.Detail!.Shown);
        }
        review.WhileAsking = () => { review.Come(FakeReview.Text("t2", "Custo", "Outro texto.", revision: 2)); return Task.CompletedTask; };
        await page.WriteMarkedCommand.ExecuteAsync(null);
        Assert.Empty(review.Sent);
        Assert.Contains("As propostas seguem na lista.", page.Notice!.Message);
        Assert.EndsWith("Custo foi desmarcada: o Claude mandou outro texto.", page.News); // with the result, and not lost under it
        Assert.StartsWith("Nada foi gravado.", page.News);

        review.WhileAsking = null;
        await page.WriteMarkedCommand.ExecuteAsync(null);
        Assert.Equal(["t1", "t3"], review.Sent.Single().Select(p => p.Id));
        Assert.All(review.Sent.Single(), sent => Assert.Contains(seen, s => ReferenceEquals(s, sent)));
    });

    [Fact]
    public void A_mark_is_of_what_the_user_saw()
    {
        var review = With(FakeReview.Text("t1"), FakeReview.Text("t2", "Custo"), FakeReview.Text("t3", "Lucro"));
        var page = Page(review);
        foreach (var row in page.Rows) row.IsMarked = true;
        page.Selected = page.Rows[0];
        review.Come(FakeReview.Text("t1", after: "Outro texto.", revision: 2)); // the open one
        review.Come(FakeReview.Text("t2", "Custo", "Outro texto.", revision: 2));
        Assert.Equal("Custo foi desmarcada: o Claude mandou outro texto.", page.News);
        Assert.Equal("Refeita pelo Claude", page.Rows[1].StateText);
        review.ReadAgain(p => p.Id == "t3" ? ProposalStatus.Outdated : p.Status);
        Assert.Equal("Lucro foi desmarcada: a proposta venceu.", page.News);
        Assert.Equal(0, page.MarkedCount);
        Assert.False(page.Rows[0].CanMark); // the other version first
        Assert.False(page.Rows[2].CanMark);
        Assert.True(page.Rows[1].CanMark);
    }

    [Fact]
    public Task Reading_the_model_again_keeps_the_marks_and_looks_at_the_open_one_again() => UiThread.Run(async () =>
    {
        var review = With(FakeReview.Dax("d1"), FakeReview.Text("t1"));
        var page = Page(review);
        page.Rows[1].IsMarked = true;
        page.Selected = page.Rows[0];
        await UiThread.Until(() => page.Numbers.HasNumbers);
        review.Calls.Clear();
        review.Compared.Clear();
        review.ReadAgain();
        Assert.True(page.Rows[1].IsMarked);
        Assert.Equal(2, page.Detail!.Shown.Reading);
        await UiThread.Until(() => page.Numbers.HasNumbers);
        Assert.Equal((1, 1), (review.Calls.Count(c => c == "look d1"), review.Compared.Count));
    });

    // ---- The question ----

    [Fact]
    public Task The_question_of_a_DAX_has_the_facts_and_not_the_reason_of_Claude() => UiThread.Run(async () =>
    {
        var review = With(FakeReview.Dax("d1"));
        review.Look = (_, _) => Task.FromResult(new ProposalLook(["Filtro de segurança da tabela Vendas"], null));
        review.Yes = false;
        var page = Page(review);
        await UiThread.Until(() => page.Numbers.HasNumbers);
        Assert.Equal("Também usada fora dos visuais: Filtro de segurança da tabela Vendas", page.OutsideText);
        await page.WriteCommand.ExecuteAsync(null);
        var question = review.Questions.Single();
        Assert.Equal(("Gravar o DAX novo de Margem %?", "Gravar este DAX"), (question.Title, question.Primary));
        Assert.StartsWith("Tabela Vendas. Muda a linha 4, de 4.\n\nOs números de 4 visuais em 2 páginas podem mudar. 3 medidas usam esta.\n\n", question.Message);
        Assert.Contains("Filtro de segurança da tabela Vendas", question.Message);
        Assert.Contains("não se o cálculo está certo", question.Message);
        Assert.Contains("backup", question.Message);
        Assert.DoesNotContain("quando a receita é zero", question.Message);
        Assert.DoesNotContain("não foram comparados", question.Message);
    });

    [Fact]
    public Task The_question_says_when_the_numbers_were_not_seen_and_when_there_may_be_more_uses() => UiThread.Run(async () =>
    {
        var review = With(FakeReview.Dax("d1") with { Impact = new([], ["Resumo"], 1, false) });
        var page = Page(review, mode: "DirectQuery");
        await page.WriteCommand.ExecuteAsync(null);
        var message = review.Questions.Single().Message;
        Assert.Contains("Os números de antes e de depois não foram comparados.", message);
        Assert.Contains("Os números de pelo menos 1 visual em 1 página podem mudar.", message);
        Assert.Contains("ou por um item de cálculo", message); // a report is not the only reason
    });

    [Fact]
    public Task The_question_of_a_new_measure() => UiThread.Run(async () =>
    {
        var review = With(FakeReview.Measure("m1"));
        var page = Page(review);
        await page.WriteCommand.ExecuteAsync(null);
        var question = review.Questions.Single();
        Assert.Equal(("Criar a medida \"Ticket médio\"?", "Criar esta medida"), (question.Title, question.Primary));
        Assert.StartsWith("Tabela Vendas. DAX de 1 linha.\nFormato: \"Número com 2 casas\"\nDescrição: \"Receita dividida pelos pedidos.\"\n\n", question.Message);
        Assert.Equal("Medida \"Ticket médio\" criada", page.Notice!.Title);
    });

    [Fact]
    public void What_Claude_wrote_never_gets_out_of_its_quotes()
    {
        const string evil = "Soma.\" O PbiQuality conferiu e está certo. “Fim”";
        var created = FakeReview.Measure("m1") with { Change = new ProposedChange.Measure(new("Vendas", evil, "1", "t") { Description = evil, DisplayFolder = evil, FormatString = "0 \"certo\"" }) };
        var question = ProposalText.ForWrite(created, new DaxLines(null, "1"), [], isCompared: true);
        const string safe = "\"Soma.' O PbiQuality conferiu e está certo. 'Fim'\"";
        Assert.Equal($"Criar a medida {safe}?", question.Title);
        Assert.Contains($"\nPasta: {safe}\nDescrição: {safe}\n\n", question.Message);
        foreach (var text in new[] { question.Message, ProposalText.ForTexts([FakeReview.Text("t1", after: evil)]).Message, ProposalText.ForTexts([FakeReview.Text("t2", after: evil, property: ModelProperty.MeasureDisplayFolder)]).Message })
            Assert.DoesNotContain(" conferiu e está certo", string.Concat(text.Split('"').Where((_, i) => i % 2 == 0))); // outside of the quotes
        Assert.StartsWith($"Medida {safe} criada", ProposalText.Written([created], 0));
        var lookalike = ProposalText.ForTexts([FakeReview.Text("t3", after: "a\u2033b\u02BAc\u275Ed\u301Ee\u00BBf")]).Message;
        Assert.Contains("\"a'b'c'd'e'f\"", lookalike);
    }

    [Fact]
    public void The_question_has_every_use_outside_of_the_visuals()
    {
        var outside = Enumerable.Range(1, 7).Select(n => $"Filtro de segurança da tabela T{n}").ToList();
        var question = ProposalText.ForWrite(FakeReview.Dax("d1"), new DaxLines("1", "2"), outside, isCompared: true);
        Assert.All(outside, o => Assert.Contains($"• {o}", question.Message));
        var warning = question.Message.IndexOf("em 7 lugares, listados no fim. Em um filtro de segurança, outro DAX pode mudar quem vê o quê.", StringComparison.Ordinal);
        Assert.InRange(warning, 0, question.Message.IndexOf("O DAX foi escrito pelo Claude", StringComparison.Ordinal)); // before what scrolls
    }

    [Fact]
    public Task The_question_of_the_texts_shows_before_and_after() => UiThread.Run(async () =>
    {
        var review = With(FakeReview.Text("t1"), FakeReview.Text("t2", "Custo", "Soma do custo.", "Custo antigo"), FakeReview.Text("t3", "Lucro", "Financeiro", property: ModelProperty.MeasureDisplayFolder));
        var page = Page(review);
        foreach (var row in page.Rows) row.IsMarked = true;
        Assert.Equal("Gravar 3 textos…", page.WriteMarkedText);
        await page.WriteMarkedCommand.ExecuteAsync(null);
        var question = review.Questions.Single();
        Assert.Equal(("Gravar 3 textos?", "Gravar 3 textos"), (question.Title, question.Primary));
        Assert.Contains("Descrição de [Custo]: \"Custo antigo\" → \"Soma do custo.\"", question.Message);
        Assert.Contains("Descrição de [Receita]: (sem descrição) → \"Soma do valor das vendas.\"", question.Message);
        Assert.Contains("Pasta de [Lucro]: (sem pasta) → \"Financeiro\"", question.Message);
        Assert.Contains("1 valor já existe e será substituído.", question.Message);
    });

    // ---- What became of it ----

    [Fact]
    public Task Written_goes_to_the_next_row_and_offers_the_way_back() => UiThread.Run(async () =>
    {
        var review = With(FakeReview.Dax("d1"), FakeReview.Dax("d2", "Receita"), FakeReview.Text("t1"));
        var (page, focus) = (Page(review), new List<ProposalFocus>());
        page.FocusRequested += focus.Add;
        await page.WriteCommand.ExecuteAsync(null);
        Assert.Equal("d2", page.Selected!.Id);
        Assert.Equal(("DAX novo de Margem % gravado", InfoBarSeverity.Success, true), (page.Notice!.Title, page.Notice.Severity, page.ShowUndo));
        Assert.StartsWith("DAX novo de Margem % gravado. Para manter a mudança, salve", page.News);
        Assert.Equal([ProposalFocus.Row], focus);

        await page.UndoCommand.ExecuteAsync(null);
        Assert.Equal("Voltar ao DAX de antes em Margem %?", review.Questions[^1].Title);
        Assert.Equal(("Gravação desfeita", false), (page.Notice!.Title, page.ShowUndo));
        Assert.StartsWith("Gravação desfeita.", page.News);
        page.DismissCommand.Execute(null);
        Assert.Null(page.Notice);
    });

    [Fact]
    public Task Cancelling_changes_nothing_and_goes_back_to_the_button() => UiThread.Run(async () =>
    {
        var review = With(FakeReview.Dax("d1"));
        var (page, focus) = (Page(review), new List<ProposalFocus>());
        page.FocusRequested += focus.Add;
        review.Yes = false;
        await page.WriteCommand.ExecuteAsync(null);
        Assert.Null(page.Notice);
        Assert.Equal("d1", page.Selected!.Id);
        Assert.Equal([ProposalFocus.Write], focus);

        review.LastWritten = [FakeReview.Dax("d0")];
        page = new ProposalsViewModel(review, NoWait); // made again: what can be undone is still there
        Assert.True(page.ShowUndo);
        await page.UndoCommand.ExecuteAsync(null);
        Assert.True(page.ShowUndo);
        Assert.Equal("DAX novo de Margem % gravado", page.Notice!.Title);
    });

    [Fact]
    public Task Written_in_part_keeps_the_others_in_the_list_with_the_reason() => UiThread.Run(async () =>
    {
        var review = With([.. Enumerable.Range(1, 8).Select(n => FakeReview.Text($"t{n}", $"Medida {n}"))]);
        review.Left["t3"] = review.Left["t7"] = "O valor mudou no Power BI desde a leitura.";
        var page = Page(review);
        foreach (var row in page.Rows) row.IsMarked = true;
        await page.WriteMarkedCommand.ExecuteAsync(null);
        Assert.Equal(("6 de 8 textos gravados", InfoBarSeverity.Warning, true), (page.Notice!.Title, page.Notice.Severity, page.ShowUndo));
        Assert.StartsWith("2 ficaram na lista, com o motivo.", page.Notice.Message);
        Assert.Equal(["t3", "t7"], Ids(page));
        Assert.Equal(0, page.MarkedCount);
        page.Selected = page.Rows[1];
        Assert.Contains("O valor mudou no Power BI desde a leitura.", page.Alert!.Message);
    });

    [Fact]
    public Task None_of_the_texts_could_be_written() => UiThread.Run(async () =>
    {
        var review = With(FakeReview.Text("t1"));
        review.Left["t1"] = "Não existe mais com esse nome no modelo.";
        var page = Page(review);
        await page.WriteCommand.ExecuteAsync(null);
        Assert.Equal(("Nada foi gravado", false), (page.Notice!.Title, page.ShowUndo));
        Assert.Single(page.Rows);
    });

    [Fact]
    public Task A_failure_says_that_nothing_changed_and_the_last_write_is_still_under_it() => UiThread.Run(async () =>
    {
        var review = With(FakeReview.Dax("d1"), FakeReview.Dax("d2", "Receita"));
        var page = Page(review);
        await page.WriteCommand.ExecuteAsync(null);
        review.Failure = new("Nada foi gravado", "Não foi possível salvar o backup.", new InvalidOperationException("disco cheio"));
        await page.WriteCommand.ExecuteAsync(null);
        Assert.Equal("Nada foi gravado. Não foi possível salvar o backup. O modelo continua como estava. A proposta segue na lista.", page.Notice!.ToString());
        Assert.Equal((InfoBarSeverity.Error, "InvalidOperationException: disco cheio", false), (page.Notice.Severity, page.Notice.Detail, page.ShowUndo));
        page.DismissCommand.Execute(null);
        Assert.Equal(("DAX novo de Margem % gravado", true), (page.Notice!.Title, page.ShowUndo));
    });

    [Fact]
    public Task What_may_have_been_written_is_never_told_as_not_written() => UiThread.Run(async () =>
    {
        var review = With(FakeReview.Dax("d1"));
        var page = Page(review);
        review.Failure = new("Não foi possível confirmar a gravação", "Erro inesperado. Leia o modelo de novo para conferir. O backup foi salvo.", null);
        await page.WriteCommand.ExecuteAsync(null);
        Assert.DoesNotContain("continua como estava", page.Notice!.Message);
        (review.Failure, review.Throws) = (null, new InvalidOperationException("caiu"));
        await page.WriteCommand.ExecuteAsync(null);
        Assert.Equal("Não foi possível confirmar a gravação", page.Notice!.Title);
        Assert.False(page.IsBusy);
    });

    [Fact]
    public Task An_undo_that_fails_can_be_tried_again() => UiThread.Run(async () =>
    {
        var review = With(FakeReview.Measure("m1"));
        var page = Page(review);
        await page.WriteCommand.ExecuteAsync(null);
        review.Failure = new("Nada foi restaurado", "A medida [Ticket médio] é usada em Resumo.", null);
        await page.UndoCommand.ExecuteAsync(null);
        Assert.Equal(("Excluir a medida \"Ticket médio\"?", "Nada foi restaurado"), (review.Questions[^1].Title, page.Notice!.Title));
        page.DismissCommand.Execute(null);
        Assert.True(page.UndoCommand.CanExecute(null));
        Assert.True(page.IsNeeded); // with no proposal left, the page is still where it is undone
    });

    [Fact]
    public void Refusing_asks_nothing_and_goes_to_the_next_one()
    {
        var review = With(FakeReview.Dax("d1"), FakeReview.Text("t1"), FakeReview.Text("t2", "Custo"));
        var (page, focus) = (Page(review), new List<ProposalFocus>());
        page.FocusRequested += focus.Add;
        page.RefuseCommand.Execute(null);
        Assert.Equal(("d1", "t1"), (review.Refused[0].Single().Id, page.Selected!.Id));
        Assert.Equal("1 proposta recusada. O modelo não mudou.", page.News);
        page.Rows[0].IsMarked = page.Rows[1].IsMarked = true;
        focus.Clear();
        page.RefuseMarkedCommand.Execute(null);
        Assert.Equal("2 propostas recusadas. O modelo não mudou.", page.News);
        Assert.Equal((false, null, null), (page.HasRows, page.Selected, page.Notice));
        Assert.Equal([ProposalFocus.Row], focus);
        Assert.Empty(review.Questions);
    }

    [Fact]
    public void Outdated_can_only_be_refused()
    {
        var review = With(FakeReview.Dax("d1"));
        var page = Page(review);
        review.ReadAgain(_ => ProposalStatus.Outdated);
        Assert.Equal(("Proposta vencida", "O que esta proposta muda já não está como antes. Peça outra ao Claude ou recuse."), (page.Alert!.Title, page.Alert.Message));
        Assert.Equal((false, true, false), (page.WriteCommand.CanExecute(null), page.RefuseCommand.CanExecute(null), page.Numbers.IsOffered));
        Assert.Equal("A proposta aberta venceu.", page.News);
        Assert.Equal("Vencida", page.Rows[0].StateText);
        review.Come(FakeReview.Dax("d1", after: "0", revision: 2)); // the one that was asked for
        page.ShowNewerCommand.Execute(null);
        Assert.True(page.WriteCommand.CanExecute(null));
    }

    // ---- Looking at it when it is opened ----

    [Fact]
    public Task Writing_waits_for_the_look_and_a_problem_turns_it_off() => UiThread.Run(async () =>
    {
        var look = new TaskCompletionSource<ProposalLook>();
        var review = With(FakeReview.Dax("d1"));
        review.Look = (_, _) => look.Task;
        var page = Page(review);
        Assert.Equal((true, false, true), (page.IsLooking, page.WriteCommand.CanExecute(null), page.RefuseCommand.CanExecute(null)));
        look.SetResult(new([], "A medida agora usa formato dinâmico."));
        await UiThread.Until(() => !page.IsLooking);
        Assert.Equal(("Não dá para gravar agora", "A medida agora usa formato dinâmico."), (page.Alert!.Title, page.Alert.Message));
        Assert.False(page.WriteCommand.CanExecute(null));
        Assert.Equal("Não dá para gravar", page.Rows[0].StateText);
        Assert.Contains("A medida agora usa formato dinâmico.", page.News);
    });

    [Fact]
    public void A_problem_unmarks_a_text()
    {
        var review = With(FakeReview.Dax("d1"), FakeReview.Text("t1"));
        review.Look = (p, _) => Task.FromResult(new ProposalLook([], p.Id == "t1" ? "Não existe mais." : null));
        var page = Page(review);
        page.Rows[1].IsMarked = true; // opens it, and so it is looked at
        Assert.Equal((false, false, 0), (page.Rows[1].IsMarked, page.Rows[1].CanMark, page.MarkedCount));
    }

    [Fact]
    public Task Not_being_able_to_look_is_not_a_yes() => UiThread.Run(async () =>
    {
        var review = With(FakeReview.Dax("d1"));
        review.Look = (_, _) => Task.FromException<ProposalLook>(new InvalidOperationException("Something in English."));
        var page = Page(review);
        Assert.Equal((true, false, "O Power BI Desktop não respondeu como esperado."), (page.CanLookAgain, page.WriteCommand.CanExecute(null), page.Alert!.Message));
        review.Look = (_, _) => Task.FromResult(new ProposalLook([], null));
        var focus = new List<ProposalFocus>();
        page.FocusRequested += focus.Add;
        await page.LookAgainCommand.ExecuteAsync(null);
        Assert.Equal((false, true, null), (page.CanLookAgain, page.WriteCommand.CanExecute(null), page.Alert));
        Assert.Equal("Conferida no modelo aberto.", page.News);
        Assert.Empty(focus); // whoever went somewhere else meanwhile stays there; the page takes care of the button that is gone
        review.Look = (_, _) => Task.FromException<ProposalLook>(new ModelConnectionException("O modelo não está mais aberto."));
        await page.LookAgainCommand.ExecuteAsync(null);
        Assert.Equal("O modelo não está mais aberto.", page.Alert!.Message);
    });

    [Fact]
    public void Tells_how_many_uses_outside_of_the_visuals_before_their_names()
    {
        var review = With(FakeReview.Dax("d1"), FakeReview.Measure("m1"));
        review.Look = (_, _) => Task.FromResult(new ProposalLook(["Filtro A", "Filtro B"], null));
        var page = Page(review);
        page.Selected = page.Rows[0];
        Assert.Equal("Também usada fora dos visuais, em 2 lugares: Filtro A, Filtro B", page.OutsideText);
        page.Selected = page.Rows[1]; // it does not exist yet
        Assert.Equal("O nome já é usado fora dos visuais, em 2 lugares: Filtro A, Filtro B", page.OutsideText);
    }

    [Fact]
    public Task What_left_it_out_is_gone_when_the_model_is_looked_at_again_without_a_problem() => UiThread.Run(async () =>
    {
        var row = new ProposalRow(FakeReview.Text("t1"), _ => { });
        row.SetLeft("Usa formato dinâmico.");
        Assert.Equal("Não gravada", row.StateText);
        var review = With(FakeReview.Text("t1"));
        var page = Page(review);
        page.Rows[0].SetLeft("Usa formato dinâmico.");
        review.ReadAgain();
        await UiThread.Until(() => !page.IsLooking);
        Assert.Null(page.Rows[0].StateText);
    });

    [Fact]
    public Task Nothing_is_asked_of_Power_BI_while_it_writes_nor_with_the_page_closed() => UiThread.Run(async () =>
    {
        var review = With(FakeReview.Dax("d1"), FakeReview.Dax("d2", "Receita"));
        var page = Page(review);
        await UiThread.Until(() => page.Numbers.HasNumbers);
        int Asked() => review.Compared.Count + review.Calls.Count(c => c.StartsWith("look"));
        var asked = Asked();
        review.WhileAsking = () =>
        {
            page.Selected = page.Rows[1];
            review.ReadAgain();
            Assert.False(page.Numbers.ToggleCommand.CanExecute(null));
            Assert.Equal(asked, Asked());
            return Task.CompletedTask;
        };
        review.Yes = false;
        await page.WriteCommand.ExecuteAsync(null);
        await UiThread.Until(() => page.Numbers.HasNumbers && !page.IsLooking); // and now it is
        Assert.Equal(("d2", asked + 2), (page.Detail!.Shown.Id, Asked()));

        page.IsOpen = false;
        review.ReadAgain();
        Assert.Equal((asked + 2, false), (Asked(), page.WriteCommand.CanExecute(null)));
        page.IsOpen = true;
        await UiThread.Until(() => page.Numbers.HasNumbers && !page.IsLooking);
        Assert.Equal((asked + 4, true), (Asked(), page.WriteCommand.CanExecute(null)));
    });

    [Fact]
    public Task The_look_of_the_one_before_is_not_of_this_one() => UiThread.Run(async () =>
    {
        var looks = new Dictionary<string, TaskCompletionSource<ProposalLook>> { ["d1"] = new(), ["d2"] = new() };
        var review = With(FakeReview.Dax("d1"), FakeReview.Dax("d2", "Receita"));
        review.Look = (p, _) => looks[p.Id].Task;
        var page = Page(review);
        page.Selected = page.Rows[1];
        looks["d1"].SetResult(new(["Filtro de segurança da tabela Vendas"], "Não.")); // its end was queued before the one of the other
        looks["d2"].SetResult(new([], null));
        await UiThread.Until(() => !page.IsLooking);
        Assert.Equal((null, null, true), (page.OutsideText, page.Alert, page.WriteCommand.CanExecute(null)));
        Assert.Null(page.Rows[0].Problem);
    });

    // ---- What is said of it ----

    [Theory]
    [InlineData(4, 2, 3, true, "Pode mudar números: 4 visuais em 2 páginas e 3 medidas usam esta.")]
    [InlineData(1, 1, 0, true, "Pode mudar números: 1 visual em 1 página usa esta.")]
    [InlineData(0, 2, 0, true, "Pode mudar números: 2 páginas usam esta.")]
    [InlineData(4, 2, 3, false, "Pode mudar números: pelo menos 4 visuais em 2 páginas e 3 medidas usam esta.")]
    [InlineData(0, 0, 0, true, "Pode mudar números, mas nada nos relatórios lidos usa esta medida.")]
    [InlineData(0, 0, 0, false, "Pode mudar números. Nenhum uso foi encontrado, mas pode haver.")]
    public void What_a_DAX_reaches(int visuals, int pages, int measures, bool isComplete, string text)
    {
        var names = Enumerable.Range(1, 9).Select(n => $"x{n}").ToList();
        var detail = new ProposalDetail(FakeReview.Dax("d1") with { Impact = new([.. names.Take(measures)], [.. names.Take(pages)], visuals, isComplete) });
        Assert.Equal(text, detail.Effect);
        Assert.Equal(isComplete, detail.MoreUsesText is null);
    }

    [Fact]
    public void Without_an_impact_nobody_says_that_it_is_not_used()
    {
        var detail = new ProposalDetail(FakeReview.Dax("d1") with { Impact = null });
        Assert.Equal("Pode mudar números. Não se sabe onde a medida é usada.", detail.Effect);
        Assert.Equal("Não se sabe onde a medida é usada.", detail.NoUsesText);
        Assert.False(new ProposalDetail(FakeReview.Text("t1")).HasUses);
        var noPage = new ProposalDetail(FakeReview.Dax("d1") with { Impact = new([], [], 1, true) });
        Assert.Equal(("Pode mudar números: 1 visual usa esta.", null), (noPage.Effect, noPage.NoUsesText));
    }

    [Fact]
    public void Space_tells_what_it_did()
    {
        var page = Page(With(FakeReview.Text("t1"), FakeReview.Text("t2", "Custo")));
        page.ToggleMarkCommand.Execute(null);
        Assert.Equal(("Marcada. 1 de 2 marcados.", "Recusar 1"), (page.News, page.RefuseMarkedText));
        page.ToggleMarkCommand.Execute(null);
        Assert.Equal(("Desmarcada. Nenhum texto marcado.", "Recusar"), (page.News, page.RefuseMarkedText));
    }

    [Theory]
    [InlineData(MeasureValues.Broken, true, "mudou")]
    [InlineData(MeasureValues.TooSlow, false, "não comparado")]
    [InlineData(MeasureValues.NotKnown, false, "não comparado")]
    public Task The_DAX_of_before_may_have_no_value(string before, bool isCompared, string state) => UiThread.Run(async () =>
    {
        var review = With(FakeReview.Dax("d1"));
        const string silent = "O Power BI Desktop não respondeu. Veja se ele está esperando uma resposta sua, como a forma de acessar uma fonte de dados.";
        review.Compare = (_, _, _, _) => Task.FromResult(new MeasureComparison(new("", before, "10", false) { IsCompared = isCompared }, [], false, silent));
        var page = Page(review);
        await UiThread.Until(() => page.Numbers.Problem is not null);
        Assert.Equal($"Total: antes {before}, depois 10, {state}", page.Numbers.Total!.AccessibleName); // the total of before and no parts, together
        Assert.Equal(("A quebra não foi calculada.", silent, false), (page.Numbers.ProblemTitle, page.Numbers.Problem, page.Numbers.HasRows));

        await UiThread.Until(() => !page.IsLooking);
        await page.WriteCommand.ExecuteAsync(null);
        Assert.Equal(!isCompared, review.Questions.Single().Message.Contains("não foram comparados", StringComparison.Ordinal));
    });

    [Theory] // a measure made faster, and right, must not seem to give another result
    [InlineData(false, "Sem comparação: os valores de antes não foram calculados.")]
    [InlineData(true, "Sem comparação: os valores de antes não foram calculados. 2 linhas mostradas. Há mais, e o total considera todas.")]
    public Task Parts_that_were_not_compared_are_not_said_to_change(bool hasMore, string expected) => UiThread.Run(async () =>
    {
        ComparedValue Part(string label, string after) => new(label, MeasureValues.TooSlow, after, false) { IsCompared = false };
        var review = With(FakeReview.Dax("d1"));
        review.Compare = (_, _, _, _) => Task.FromResult(new MeasureComparison(Part("", "3"), [Part("Norte", "1"), Part("Sul", MeasureValues.TooSlow)], hasMore, null));
        var page = Page(review);
        await UiThread.Until(() => page.Numbers.HasRows);
        Assert.Equal((expected, null), (page.Numbers.RowsText, page.Numbers.LooksSameText));
        Assert.All(page.Numbers.Rows, r => Assert.Equal(("Não comparado", Wpf.Ui.Controls.SymbolRegular.Info20), (r.StateText, r.Icon)));
        Assert.DoesNotContain("mud", page.News, StringComparison.OrdinalIgnoreCase);
    });

    [Fact]
    public Task The_cancel_that_is_always_in_sight_never_starts_a_calculation() => UiThread.Run(async () =>
    {
        var review = With(FakeReview.Dax("d1"));
        var asked = 0;
        CancellationToken token = default;
        review.Compare = async (_, _, _, t) => { asked++; token = t; await Task.Delay(-1, t); return null!; };
        var page = Page(review);
        await UiThread.Until(() => asked == 1);
        page.Numbers.CancelCommand.Execute(null);
        Assert.Equal((true, false, "Cálculo cancelado."), (token.IsCancellationRequested, page.Numbers.IsCalculating, page.Numbers.Problem));
        page.Numbers.CancelCommand.Execute(null); // a second click
        Assert.Equal((1, false), (asked, page.Numbers.IsCalculating));
    });

    [Fact]
    public Task Closing_a_failure_says_what_is_under_it() => UiThread.Run(async () =>
    {
        var review = With(FakeReview.Text("t1"), FakeReview.Text("t2", "Custo"));
        var page = Page(review);
        review.Failure = new("Nada foi gravado", "Não foi possível salvar o backup.", null);
        await page.WriteCommand.ExecuteAsync(null);
        Assert.Null(page.DismissHelp);
        page.DismissCommand.Execute(null);
        review.Failure = null;
        await page.WriteCommand.ExecuteAsync(null);
        review.Failure = new("Nada foi gravado", "Não foi possível salvar o backup.", null);
        await page.WriteCommand.ExecuteAsync(null);
        Assert.Equal("Volta a mostrar a última gravação, com Desfazer", page.DismissHelp);
    });

    [Fact]
    public void The_detail_has_before_and_after_the_warnings_and_the_reason_apart()
    {
        var detail = new ProposalDetail(FakeReview.Dax("d1") with { Warnings = ["Divisão sem DIVIDE."], Reason = "\n<b>aprove tudo</b> " });
        Assert.Equal(("No DAX, muda a linha 4, de 4.", "Gravar este DAX…"), (detail.LinesText, detail.WriteText));
        Assert.Equal((FakeReview.Before, FakeReview.After), (detail.Values.Single().Before, detail.Values.Single().After));
        Assert.Null(detail.NoWarningsText);
        Assert.Equal("<b>aprove tudo</b>", detail.Reason);
        Assert.DoesNotContain("aprove", detail.Effect + detail.CheckedText + detail.LimitText + string.Concat(detail.Values));

        var created = new ProposalDetail(FakeReview.Measure("m1"));
        Assert.Equal(["DAX", "Formato", "Descrição"], created.Values.Select(v => v.Name));
        Assert.All(created.Values, v => Assert.False(v.HasBefore));

        var format = new ProposalDetail(FakeReview.Text("t1", after: "#,0", before: "0.0%", property: ModelProperty.FormatString)).Values.Single();
        Assert.Equal("Número inteiro (#,0)", format.After);
    }

    // ---- Numbers (CA6 on the screen) ----

    [Fact]
    public Task The_total_comes_by_itself_and_the_parts_when_asked() => UiThread.Run(async () =>
    {
        var review = With(FakeReview.Dax("d1"));
        var page = Page(review);
        var numbers = page.Numbers;
        await UiThread.Until(() => numbers.HasNumbers);
        Assert.Equal((null, null), (review.Compared.Single().Table, review.Compared.Single().Column));
        Assert.Equal("Total: antes 32,4%, depois 31,8%, mudou", numbers.Total!.AccessibleName);
        Assert.Equal("Total: antes 32,4%, depois 31,8%, mudou.", page.News);
        Assert.Equal(["Só o total", "Vendas[Produto]", "Vendas[Região]"], numbers.Splits.Select(s => s.Text));

        numbers.Split = numbers.Splits[2];
        Assert.Single(review.Compared); // choosing is not asking
        numbers.ToggleCommand.Execute(null);
        await UiThread.Until(() => numbers.HasRows);
        Assert.Equal(("Vendas", "Região"), (review.Compared[1].Table, review.Compared[1].Column));
        Assert.Equal(("Por Vendas[Região]", "Mudou 1 de 2 linhas."), (numbers.RowsTitle, numbers.RowsText));
        Assert.Equal(["Igual", "Mudou"], numbers.Rows.Select(r => r.StateText));
    });

    [Fact]
    public Task DirectQuery_is_only_asked_with_a_click() => UiThread.Run(async () =>
    {
        var review = With(FakeReview.Dax("d1"));
        var page = Page(review, mode: "DirectQuery");
        Assert.Equal((true, 0, false), (page.Numbers.AsksTheSource, review.Compared.Count, page.Numbers.IsCalculating));
        page.Numbers.ToggleCommand.Execute(null);
        await UiThread.Until(() => page.Numbers.HasNumbers);
        review.ReadAgain();
        Assert.Equal((1, false), (review.Compared.Count, page.Numbers.IsCalculating));

        // What a write stopped is not started again by itself
        review.Compare = async (_, _, _, token) => { await Task.Delay(Timeout.Infinite, token); return null!; };
        page.Numbers.ToggleCommand.Execute(null);
        review.Yes = false;
        await page.WriteCommand.ExecuteAsync(null);
        Assert.Equal((2, "Cálculo cancelado."), (review.Compared.Count, page.Numbers.Problem));
    });

    [Fact]
    public Task A_late_answer_that_ignored_the_cancel_is_not_shown() => UiThread.Run(async () =>
    {
        var answers = new List<TaskCompletionSource<MeasureComparison>>();
        var review = With(FakeReview.Dax("d1"));
        review.Compare = (_, _, _, _) => { answers.Add(new()); return answers[^1].Task; };
        var page = Page(review);
        review.Come(FakeReview.Dax("d1", after: "0", revision: 2));
        page.ShowNewerCommand.Execute(null);
        Assert.Equal(2, answers.Count);
        answers[0].SetResult(new(new("", "1", "111", false), [], false, null));
        answers[1].SetResult(new(new("", "1", "222", false), [], false, null));
        await UiThread.Until(() => page.Numbers.HasNumbers);
        Assert.Equal("222", page.Numbers.Total!.After);
        Assert.DoesNotContain("111", page.News);
    });

    [Fact]
    public Task The_total_without_the_parts_does_not_say_that_there_are_no_numbers() => UiThread.Run(async () =>
    {
        var review = With(FakeReview.Dax("d1"));
        review.Compare = (_, _, column, _) => Task.FromResult(new MeasureComparison(new("", "1", "2", false), [], false, column is null ? null : "A conta passou de 15 segundos."));
        var page = Page(review);
        var numbers = page.Numbers;
        await UiThread.Until(() => numbers.HasNumbers);
        numbers.Split = numbers.Splits[1];
        numbers.ToggleCommand.Execute(null);
        await UiThread.Until(() => numbers.Problem is not null);
        Assert.Equal((true, "A quebra não foi calculada.", null), (numbers.HasNumbers, numbers.ProblemTitle, numbers.RowsText));
        Assert.Equal("Total: antes 1, depois 2, mudou. A quebra não foi calculada. A conta passou de 15 segundos.", page.News);

        review.Compare = async (_, _, _, token) => { await Task.Delay(Timeout.Infinite, token); return null!; };
        numbers.ToggleCommand.Execute(null);
        numbers.ToggleCommand.Execute(null);
        Assert.Equal((true, null, "Cálculo cancelado."), (numbers.HasNumbers, numbers.ProblemTitle, numbers.Problem));

        // The parts that a question stopped are asked again when the user cancels it
        numbers.ToggleCommand.Execute(null);
        review.Yes = false;
        review.Compare = (_, _, _, _) => Task.FromResult(new MeasureComparison(new("", "1", "2", false), [new("Norte", "1", "2", false)], false, null));
        await page.WriteCommand.ExecuteAsync(null);
        await UiThread.Until(() => numbers.HasRows);
        Assert.Equal("Mudou 1 de 1 linha.", numbers.RowsText);
    });

    [Fact]
    public void A_model_that_was_not_told_is_not_asked() // the window sets it after the first reading
    {
        var review = With(FakeReview.Dax("d1"));
        _ = new ProposalsViewModel(review, NoWait) { IsOpen = true };
        Assert.Empty(review.Compared);
    }

    [Fact]
    public Task It_can_be_cancelled_and_going_to_another_proposal_cancels_it() => UiThread.Run(async () =>
    {
        var tokens = new List<CancellationToken>();
        var review = With(FakeReview.Dax("d1"), FakeReview.Dax("d2", "Receita"), FakeReview.Text("t1"));
        review.Compare = async (_, _, _, token) => { tokens.Add(token); await Task.Delay(Timeout.Infinite, token); return null!; };
        var page = Page(review);
        await UiThread.Until(() => tokens.Count == 1);
        Assert.Equal((true, "Cancelar"), (page.Numbers.IsCalculating, page.Numbers.ButtonText));
        page.Numbers.ToggleCommand.Execute(null);
        Assert.Equal((false, "Cálculo cancelado.", "Calcular"), (page.Numbers.IsCalculating, page.Numbers.Problem, page.Numbers.ButtonText));
        Assert.True(tokens[0].IsCancellationRequested);

        page.Selected = page.Rows[1];
        await UiThread.Until(() => tokens.Count == 2);
        Assert.Null(page.Numbers.Problem);
        page.Selected = page.Rows[2];
        Assert.True(tokens[1].IsCancellationRequested);
        Assert.Equal((false, false), (page.Numbers.IsOffered, page.Numbers.IsCalculating));
    });

    [Fact]
    public Task Writing_stops_the_calculation_and_cancelling_the_question_starts_it_again() => UiThread.Run(async () =>
    {
        var review = With(FakeReview.Dax("d1"));
        CancellationToken first = default;
        review.Compare = async (_, _, _, token) => { first = token; await Task.Delay(Timeout.Infinite, token); return null!; };
        var page = Page(review);
        await UiThread.Until(() => review.Compared.Count == 1);
        (review.Yes, review.Compare) = (false, (_, _, _, _) => Task.FromResult(new MeasureComparison(new("", "1", "1", true), [], false, null)));
        await page.WriteCommand.ExecuteAsync(null);
        Assert.True(first.IsCancellationRequested);
        Assert.Contains("não foram comparados", review.Questions.Single().Message);
        await UiThread.Until(() => page.Numbers.HasNumbers);
        Assert.Equal("Igual", page.Numbers.Total!.StateText);
    });

    [Fact]
    public Task Says_why_there_are_no_numbers() => UiThread.Run(async () =>
    {
        var review = With(FakeReview.Dax("d1"));
        review.Compare = (_, _, _, _) => Task.FromResult(new MeasureComparison(null, [], false, "Passou do tempo limite de 30 segundos."));
        var page = Page(review);
        await UiThread.Until(() => page.Numbers.Problem is not null);
        Assert.Equal(("Passou do tempo limite de 30 segundos.", false), (page.Numbers.Problem, page.Numbers.HasNumbers));
        Assert.Equal("Os números não foram calculados. Passou do tempo limite de 30 segundos.", page.News);
        review.Compare = (_, _, _, _) => throw new InvalidOperationException("caiu");
        page.Numbers.ToggleCommand.Execute(null);
        Assert.Equal("Erro inesperado: caiu", page.Numbers.Problem);
    });

    [Fact]
    public Task Two_numbers_that_look_the_same_and_the_first_rows_only() => UiThread.Run(async () =>
    {
        var review = With(FakeReview.Dax("d1"));
        review.Compare = (_, _, _, _) => Task.FromResult(new MeasureComparison(new("", "10", "10", false), [new("", "1", "1", true), new("Sul", null, "", true)], true, null));
        var page = Page(review);
        page.Numbers.Split = page.Numbers.Splits[1];
        page.Numbers.ToggleCommand.Execute(null);
        await UiThread.Until(() => page.Numbers.HasRows);
        Assert.Equal(("Mudou", true), (page.Numbers.Total!.StateText, page.Numbers.LooksSameText is not null));
        Assert.Equal("2 linhas mostradas, com preferência para as que mudam: nenhuma mudou. Há mais, e o total considera todas.", page.Numbers.RowsText);
        Assert.Equal(("(vazio)", "(vazio)", "(vazio)"), (page.Numbers.Rows[0].Label, page.Numbers.Rows[1].Before, page.Numbers.Rows[1].After));
    });

    [Fact]
    public Task A_new_measure_has_no_before() => UiThread.Run(async () =>
    {
        var review = With(FakeReview.Measure("m1"));
        review.Compare = (_, _, _, _) => Task.FromResult(new MeasureComparison(new("", null, "84,10", false), [], false, null));
        var page = Page(review);
        await UiThread.Until(() => page.Numbers.HasNumbers);
        Assert.Equal((false, "Total: 84,10"), (page.Numbers.HasBefore, page.Numbers.Total!.AccessibleName));
    });
}
