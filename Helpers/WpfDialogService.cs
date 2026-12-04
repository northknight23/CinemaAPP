using System.IO;
using CinemaAPP.Services;
using Microsoft.Win32;

namespace CinemaAPP.Helpers
{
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
