using System.Windows.Input;

namespace ExcelLinkManager.Wpf.Infrastructure;

public sealed class RelayCommand(Action execute,Func<bool>? canExecute=null):ICommand
{
    public event EventHandler? CanExecuteChanged;
    public bool CanExecute(object? parameter)=>canExecute?.Invoke()??true;
    public void Execute(object? parameter){if(CanExecute(parameter))execute();}
    public void Refresh()=>CanExecuteChanged?.Invoke(this,EventArgs.Empty);
}
public sealed class AsyncRelayCommand(Func<Task> execute,Func<bool>? canExecute=null):ICommand
{
    private bool _running;
    public event EventHandler? CanExecuteChanged;
    public bool CanExecute(object? parameter)=>!_running&&(canExecute?.Invoke()??true);
    public async void Execute(object? parameter)
    {
        if(!CanExecute(parameter))return;
        _running=true;Refresh();
        try{await execute();}
        finally{_running=false;Refresh();}
    }
    public void Refresh()=>CanExecuteChanged?.Invoke(this,EventArgs.Empty);
}
