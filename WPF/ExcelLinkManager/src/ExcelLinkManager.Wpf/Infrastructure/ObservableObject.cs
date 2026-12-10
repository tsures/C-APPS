using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace ExcelLinkManager.Wpf.Infrastructure;

public abstract class ObservableObject : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    protected void Raise([CallerMemberName] string? name=null)=>PropertyChanged?.Invoke(this,new PropertyChangedEventArgs(name));
    protected bool SetProperty<T>(ref T storage,T value,[CallerMemberName] string? name=null)
    {
        if(EqualityComparer<T>.Default.Equals(storage,value))return false;
        storage=value;Raise(name);return true;
    }
}
