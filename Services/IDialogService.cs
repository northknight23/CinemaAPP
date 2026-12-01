using System.IO;
using Microsoft.Win32;

namespace CinemaAPP.Services
{
    public interface IDialogService
    {
        string? PickImageFile(string? initialDirectory = null);
    }

    public sealed class WpfDialogService : IDialogService
    {
        public string? PickImageFile(string? initialDirectory = null)
        {
            var dialog = new OpenFileDialog
            {
                Title = "Chọn ảnh poster phim",
                Filter = "Ảnh (*.jpg;*.jpeg;*.png;*.webp)|*.jpg;*.jpeg;*.png;*.webp|Tất cả (*.*)|*.*"
            };

            if (!string.IsNullOrWhiteSpace(initialDirectory) && Directory.Exists(initialDirectory))
                dialog.InitialDirectory = initialDirectory;

            return dialog.ShowDialog() == true ? dialog.FileName : null;
        }
    }
}
