using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PbiQuality.App.Services;
using PbiQuality.Assist;
using Wpf.Ui.Controls;

namespace PbiQuality.App.ViewModels;

/// <summary>Where the keyboard goes in the card.</summary>
public enum ClaudeFocus
{
    TurnOn,
    /// <summary>Of the question: Enter does not turn it on.</summary>
    Cancel,
    TurnOff,
}

/// <summary>One line of what Claude read: when, and what it asked for.</summary>
public sealed record ReadingRow(DateTimeOffset At, string What)
{
    public string Time => ClaudeViewModel.TimeOf(At);
    public string AccessibleName => $"{Time}, {What}";
    public override string ToString() => AccessibleName;
}

/// <summary>
/// The card "Claude" of Configurações: lets Claude read the report of this window, after the person saw what goes and what does not (CLAUDE.md rule 1).
/// Use from the UI thread.
/// </summary>
/// <param name="fileName">Of the report that is open now; null when it is not known.</param>
/// <param name="showExtension">Null when PbiQuality is not installed: there is nothing for Claude to open.</param>
public sealed partial class ClaudeViewModel : ObservableObject
{
    private readonly IClaudeLink _link;
    private readonly Func<string?> _fileName;
    private readonly Action? _showExtension;
    private ClaudeLinkState _state;

    public ClaudeViewModel(IClaudeLink link, Func<string?> fileName, Action? showExtension = null)
    {
        (_link, _fileName, _showExtension, _state) = (link, fileName, showExtension, link.State);
        link.Changed += Refresh; // the same life as the window
        Refresh();
    }

    // The list is the one of what the answers have, whole, and not a copy (CA4).
    public static IReadOnlyList<string> Goes => SharedWithClaude.Goes;
    public static IReadOnlyList<string> NeverGoes => SharedWithClaude.NeverGoes;

    public bool IsOn => _state != ClaudeLinkState.Off;

    public string StateText => _state switch
    {
        ClaudeLinkState.Off => "Desligado. O Claude não lê nada deste relatório." + (Readings.Count > 0 ? " As propostas que já chegaram ficam." : ""),
        ClaudeLinkState.Waiting => "Ligado. Esperando o Claude: abra o aplicativo dele e pergunte sobre este relatório.",
        _ => "Claude conectado." + (Readings.Count > 0 ? $" Última leitura às {Readings[0].Time}." : ""),
    };

    /// <summary>Installing it is done once, in Claude. After it connects there is no need to say it.</summary>
    public string? FirstTimeText => _state == ClaudeLinkState.Connected ? null
        : _showExtension is null ? "Para o Claude chegar até aqui, falta a extensão dele, que vem com o PbiQuality instalado. Instale o PbiQuality, ou instale de novo se ele já está instalado."
        : "Na primeira vez, instale a extensão no aplicativo do Claude: Configurações > Aplicativo para desktop > Extensões > Configurações avançadas > Instalar extensão, e escolha o arquivo PbiQuality.mcpb.";
    public bool ShowsExtension => FirstTimeText is not null && _showExtension is not null;

    /// <summary>For a screen reader: that it turned on, connected or turned off, and not each reading.</summary>
    [ObservableProperty] private string _news = "";

    public SymbolRegular Icon => _state switch
    {
        ClaudeLinkState.Off => SymbolRegular.PlugDisconnected24,
        ClaudeLinkState.Waiting => SymbolRegular.Clock24,
        _ => SymbolRegular.PlugConnected24,
    };

    /// <summary>What was read in this session, the newest first. It stays after it is turned off: what was read does not come back.</summary>
    public ObservableCollection<ReadingRow> Readings { get; } = [];
    public bool HasReadings => Readings.Count > 0;
    public string? NothingReadText => IsOn && !HasReadings ? "O Claude ainda não leu nada nesta sessão." : null;

    /// <summary>The question has the place of the card.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowTurnOn), nameof(ShowTurnOff))]
    private bool _isAsking;

    [ObservableProperty] private string _question = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AskCommand), nameof(AllowCommand), nameof(CancelAskingCommand), nameof(TurnOffCommand))]
    private bool _isWorking;

    /// <summary>Why it could not be turned on or off.</summary>
    [ObservableProperty] private string? _errorTitle;
    [ObservableProperty] private string? _error;

    public bool ShowTurnOn => !IsOn && !IsAsking;
    public bool ShowTurnOff => IsOn && !IsAsking;

    public event Action<ClaudeFocus>? FocusRequested;

    private bool CanAct() => !IsWorking;

    [RelayCommand(CanExecute = nameof(CanAct))]
    private void Ask()
    {
        if (IsOn) return;
        (ErrorTitle, Error) = (null, null);
        SetQuestion();
        IsAsking = true;
        FocusRequested?.Invoke(ClaudeFocus.Cancel);
    }

    [RelayCommand]
    private void ShowExtension()
    {
        (ErrorTitle, Error) = (null, null);
        try { _showExtension?.Invoke(); }
        catch (Exception ex) { (ErrorTitle, Error) = ("Não foi possível abrir a pasta", ex.Message); }
    }

    private void SetQuestion() => Question = $"Deixar o Claude ler {(_fileName() is { Length: > 0 } name ? name : "este relatório")}?";

    /// <summary>The model was read again.</summary>
    /// <param name="isAnother">What the person let Claude read, or was being asked about, is the one of before: it has to be asked again.</param>
    public async Task OnModelReadAsync(bool isAnother)
    {
        if (!isAnother)
        {
            if (IsAsking) SetQuestion(); // "Salvar como" gives it another name
            return;
        }
        IsAsking = false;
        try { await _link.TurnOffAsync(); }
        catch (Exception) { } // the pipe closed before anything that could fail
    }

    [RelayCommand(CanExecute = nameof(CanAct))]
    private void CancelAsking()
    {
        IsAsking = false;
        FocusRequested?.Invoke(ClaudeFocus.TurnOn);
    }

    /// <summary>Only from the question, with the lists on the screen.</summary>
    [RelayCommand(CanExecute = nameof(CanAct))]
    private async Task AllowAsync()
    {
        if (!IsAsking) return;
        IsWorking = true;
        string? problem;
        try { problem = await _link.TurnOnAsync(); }
        catch (Exception ex) { problem = $"Erro inesperado: {ex.Message}"; }
        (IsWorking, IsAsking) = (false, false);
        End("Não foi possível ligar", problem);
    }

    [RelayCommand(CanExecute = nameof(CanAct))]
    private async Task TurnOffAsync()
    {
        (ErrorTitle, Error) = (null, null);
        IsWorking = true;
        string? problem = null;
        try { await _link.TurnOffAsync(); }
        catch (Exception ex) { problem = $"Erro inesperado: {ex.Message}"; }
        IsWorking = false;
        End("Não foi possível desligar", problem);
    }

    private void End(string title, string? problem)
    {
        Refresh();
        if (problem is not null) (ErrorTitle, Error) = (title, problem);
        FocusRequested?.Invoke(IsOn ? ClaudeFocus.TurnOff : ClaudeFocus.TurnOn);
        if (problem is null) return;
        News = "";
        News = $"{title}. {problem}";
    }

    private void Refresh()
    {
        var before = _state;
        _state = _link.State;
        var latest = _link.Readings.Select(r => new ReadingRow(r.At, r.What)).ToList();
        // Only the new ones get in, on top: the list is not made again while someone reads it.
        var added = Readings.Count == 0 ? latest.Count : latest.IndexOf(Readings[0]);
        if (added < 0)
        {
            Readings.Clear();
            added = latest.Count;
        }
        for (var i = added - 1; i >= 0; i--) Readings.Insert(0, latest[i]);
        while (Readings.Count > latest.Count) Readings.RemoveAt(Readings.Count - 1);

        foreach (var name in new[] { nameof(IsOn), nameof(StateText), nameof(Icon), nameof(HasReadings), nameof(NothingReadText), nameof(ShowTurnOn), nameof(ShowTurnOff), nameof(FirstTimeText), nameof(ShowsExtension) })
            OnPropertyChanged(name);
        if (_state != before) News = StateText;
    }

    internal static string TimeOf(DateTimeOffset at) => at.ToLocalTime().ToString("HH:mm");
}
