using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PbiQuality.App.Services;

namespace PbiQuality.App.ViewModels;

/// <summary>Settings: turns the screen reader of Windows on and off, and shows how it is now.</summary>
public sealed partial class NarratorViewModel(INarrator narrator, Func<Task>? wait = null) : ObservableObject
{
    private const int Checks = 20;
    private readonly Func<Task> _wait = wait ?? (() => Task.Delay(250));

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StateText), nameof(ButtonText))]
    private bool _isOn = narrator.IsRunning;

    [ObservableProperty] private string? _error;

    public string StateText => IsOn ? "O Narrador está ligado." : "O Narrador está desligado.";
    public string ButtonText => IsOn ? "Desligar o Narrador" : "Ligar o Narrador";

    /// <summary>It can also be turned on or off outside the app.</summary>
    public void Refresh()
    {
        if (ToggleCommand.IsRunning) return;
        var before = IsOn;
        IsOn = narrator.IsRunning;
        if (IsOn != before) Error = null;
    }

    [RelayCommand]
    private async Task ToggleAsync()
    {
        Error = null;
        // Decide by how it is now, not by the screen: the keys that close it would also open it.
        var on = !narrator.IsRunning;
        if (on == IsOn)
        {
            IsOn = !on;
            return; // it changed outside the app; the button now says the right thing
        }

        var asked = on ? narrator.Start() : narrator.Stop();
        for (var i = 0; asked && i < Checks && narrator.IsRunning != on; i++) await _wait();

        IsOn = narrator.IsRunning;
        if (IsOn != on)
            Error = $"Não foi possível {(on ? "ligar" : "desligar")} o Narrador por aqui. Use Ctrl+Win+Enter ou as Configurações do Windows, em Acessibilidade.";
    }
}
