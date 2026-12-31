using System.ComponentModel;
using System.Runtime.InteropServices;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PbiQuality.App.Installing;

namespace PbiQuality.App.ViewModels;

/// <summary>
/// The window that installs, updates or removes the tool: asks the installer and shows one screen at a time. Opening the downloaded
/// file already installs, when there is nothing to choose; removing always waits for a click.
/// </summary>
public sealed partial class InstallViewModel(IInstaller installer, bool isRemoving, Action<string> copyToClipboard) : ObservableObject
{
    private StoredData _data = new(0, 0, 0, 0, 0);
    private ButtonOwner _button;
    /// <summary>When the window looked: trying again does not turn a first installation into an update.</summary>
    private bool _hadProgram;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ErasingWarning))]
    private InstallScreen _screen = InstallScreens.Working(isRemoving ? "Remover o PbiQuality" : "Instalar o PbiQuality", "Olhando o que já está instalado…");

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ErasingWarning))]
    private bool _eraseData;

    /// <summary>What the last button did, when the screen stays the same ("copiado").</summary>
    [ObservableProperty]
    private string? _notice;

    public string WindowTitle => isRemoving ? "Remover o PbiQuality" : "Instalar o PbiQuality";

    public string? ErasingWarning => EraseData && Screen.DataChoice is not null ? InstallScreens.ErasingWarning(_data) : null;

    /// <summary>The program left the computer: nothing else can be done in this process.</summary>
    public bool WasRemoved { get; private set; }

    public event Action? CloseRequested;
    public event Action? UseRequested;

    public async Task StartAsync()
    {
        InstallFacts facts;
        try
        {
            // In the middle of it, what is on the computer says nothing yet: the button is still missing while Windows waits for the permission.
            if (await installer.IsBusyElsewhereAsync())
            {
                Screen = isRemoving ? InstallScreens.AfterRemoval(new RemoveResult(RemoveOutcome.AlreadyInstalling, []), erased: false, _button) : InstallScreens.AlreadyInstalling;
                return;
            }
            facts = await Task.Run(installer.ReadFacts);
        }
        catch (Exception ex)
        {
            Screen = InstallScreens.CannotLook(ex.Message, isRemoving);
            return;
        }
        _hadProgram = facts.HasInstalled;
        if (!isRemoving && InstallSituations.InstallsAtOnce(facts))
        {
            await InstallAsync(isOnlyButton: false);
            return;
        }
        if (!isRemoving || facts.IsElevated)
        {
            Screen = InstallScreens.Offer(facts);
            return;
        }
        _data = await Task.Run(installer.CountData);
        _button = facts.Button;
        Screen = InstallScreens.OfferRemoval(_data, _button);
    }

    [RelayCommand]
    private async Task RunAsync(InstallAction action)
    {
        Notice = null;
        switch (action)
        {
            case InstallAction.Install: await InstallAsync(isOnlyButton: false); break;
            case InstallAction.RegisterButton: await InstallAsync(isOnlyButton: true); break;
            case InstallAction.Remove: await RemoveAsync(); break;
            case InstallAction.LookAgain: await StartAsync(); break;
            case InstallAction.UseWithoutInstalling: UseRequested?.Invoke(); break;
            case InstallAction.Close: CloseRequested?.Invoke(); break;
            case InstallAction.CopyForSupport: Copy(); break;
            case InstallAction.OpenInstalled: OpenInstalled(); break;
        }
    }

    private async Task InstallAsync(bool isOnlyButton)
    {
        if (!Screen.IsBusy) Screen = InstallScreens.Working(WindowTitle, "Preparando…"); // from the first moment, so that the window cannot be closed in the middle
        try
        {
            var steps = Steps(InstallScreens.Installing(await Task.Run(installer.ReadFacts), isOnlyButton));
            InstallResult result;
            try { result = isOnlyButton ? await installer.RegisterButtonAsync(steps) : await installer.InstallAsync(steps); }
            catch (Exception ex) { result = new InstallResult(InstallOutcome.Failed, Detail: ex.Message); }
            Screen = InstallScreens.After(result, await Task.Run(installer.ReadFacts), _hadProgram);
        }
        catch (Exception ex) // whatever it is, the window cannot stay busy: it would not close
        {
            Screen = InstallScreens.CannotLook(ex.Message, isRemoving);
        }
    }

    private async Task RemoveAsync()
    {
        var erase = EraseData;
        var steps = Steps(InstallScreens.Working("Removendo o PbiQuality…", "Preparando…"));
        RemoveResult result;
        try
        {
            result = await installer.RemoveAsync(erase, steps);
        }
        catch (Exception ex)
        {
            Screen = InstallScreens.RemovalStopped(ex.Message);
            return;
        }
        WasRemoved = result.Outcome == RemoveOutcome.Removed;
        Screen = InstallScreens.AfterRemoval(result, erase, _button);
    }

    /// <summary>Busy from the first moment, so that the window cannot be closed in the middle.</summary>
    private IProgress<string> Steps(InstallScreen work)
    {
        Screen = work;
        // A step may arrive after the end: only the busy screen can change.
        return new Progress<string>(step => { if (Screen.IsBusy) Screen = work with { Message = step }; });
    }

    private void Copy()
    {
        try
        {
            copyToClipboard(installer.SupportText);
            Notice = "Instruções copiadas.";
        }
        catch (ExternalException)
        {
            Notice = "Outro programa está usando a área de transferência. Tente de novo.";
        }
    }

    private void OpenInstalled()
    {
        try
        {
            installer.OpenInstalled();
            CloseRequested?.Invoke();
        }
        catch (Win32Exception ex)
        {
            Notice = "O Windows não abriu o programa: " + ex.Message;
        }
    }
}
