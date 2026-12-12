using System.Windows.Input;

namespace CSharpStudio.ViewModels;

public sealed class RelayCommand : ICommand
{
    readonly Action _execute;

    public RelayCommand(Action execute) => _execute = execute;

    public event EventHandler? CanExecuteChanged { add { } remove { } }

    public bool CanExecute(object? parameter) => true;

    public void Execute(object? parameter) => _execute();
}
