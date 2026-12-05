using System;
using System.Threading.Tasks;
using System.Windows.Input;

namespace CinemaAPP.Helpers
{
    /// <summary>
    /// Command bất đồng bộ thay cho async void: tự khóa nút khi đang chạy và bắt lỗi an toàn.
    /// </summary>
    public sealed class AsyncRelayCommand : ICommand
    {
        private readonly Func<object?, Task> execute;
        private readonly Func<object?, bool>? canExecute;
        private readonly Action<Exception>? onError;
        private bool running;

        public AsyncRelayCommand(
            Func<object?, Task> execute,
            Func<object?, bool>? canExecute = null,
            Action<Exception>? onError = null)
        {
            this.execute = execute ?? throw new ArgumentNullException(nameof(execute));
            this.canExecute = canExecute;
            this.onError = onError;
        }

        public bool CanExecute(object? parameter) => !running && (canExecute?.Invoke(parameter) ?? true);

        public async void Execute(object? parameter)
        {
            running = true;
            CommandManager.InvalidateRequerySuggested();
            try
            {
                await execute(parameter);
            }
            catch (Exception ex) when (onError != null)
            {
                onError(ex);
            }
            finally
            {
                running = false;
                CommandManager.InvalidateRequerySuggested();
            }
        }

        public event EventHandler? CanExecuteChanged
        {
            add => CommandManager.RequerySuggested += value;
            remove => CommandManager.RequerySuggested -= value;
        }
    }
}
