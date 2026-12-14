using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using OfflinePos.Core.Common;

namespace OfflinePos.App.Infrastructure;

public abstract partial class ViewModelBase : ObservableObject
{
    [ObservableProperty] private bool _isBusy;

    protected static Session Session => AppHost.Session;

    /// <summary>Called each time the page is shown.</summary>
    public virtual void OnActivated() { }

    /// <summary>Runs a user action, shows business errors as messages. Returns true on success.</summary>
    protected static bool Try(Action action)
    {
        Ui.CommitEdits();
        try
        {
            action();
            return true;
        }
        catch (Exception ex)
        {
            Dialogs.Exception(ex);
            return false;
        }
    }

    /// <summary>Runs slow read-only work (reports) off the UI thread.</summary>
    protected async Task<T?> RunBusyAsync<T>(Func<T> work) where T : class
    {
        Ui.CommitEdits();
        IsBusy = true;
        try
        {
            return await Task.Run(work);
        }
        catch (Exception ex)
        {
            Dialogs.Exception(ex);
            return null;
        }
        finally
        {
            IsBusy = false;
        }
    }

    protected static void Demand(Permission p) => Session.Actor.Demand(p);
}

/// <summary>Base for dialog windows' view-models: closes the window with a result.</summary>
public abstract class DialogViewModel : ViewModelBase
{
    public Window? Window { get; set; }

    protected void Close(bool result)
    {
        if (Window == null) return;
        Window.DialogResult = result;
        Window.Close();
    }
}
