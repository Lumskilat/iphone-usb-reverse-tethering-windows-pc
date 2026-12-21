using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;

namespace UsbShare.ViewModels;

/// <summary>
/// Fondasi MVVM yang ramping: notifikasi perubahan properti dan command.
/// Sengaja tanpa library, supaya jelas apa yang sebenarnya terjadi.
/// Kalau project membesar, CommunityToolkit.Mvvm menggantikan file ini.
/// </summary>
public abstract class ViewModelBase : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        OnPropertyChanged(name);
        return true;
    }

    protected void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>Command sederhana untuk di-binding ke Button dan menu.</summary>
public sealed class RelayCommand(Action execute, Func<bool>? canExecute = null) : ICommand
{
    public bool CanExecute(object? parameter) => canExecute?.Invoke() ?? true;
    public void Execute(object? parameter) => execute();

    // CommandManager memberi tahu WPF untuk mengecek ulang CanExecute
    // saat fokus/input berubah. Panggil RaiseCanExecuteChanged kalau
    // keadaan berubah karena sebab lain (mis. selesai memuat data).
    public event EventHandler? CanExecuteChanged
    {
        add => CommandManager.RequerySuggested += value;
        remove => CommandManager.RequerySuggested -= value;
    }

    public static void RaiseCanExecuteChanged() => CommandManager.InvalidateRequerySuggested();
}
