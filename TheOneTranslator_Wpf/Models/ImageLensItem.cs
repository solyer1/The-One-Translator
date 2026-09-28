using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Media.Imaging;
using TheOneTranslator.Core;

namespace TheOneTranslator.Models
{
    public class ImageLensItem : ObservableObject, IDisposable
    {
        private string _fileName = string.Empty;
        private string _status = "Pending";
        private string _statusColor = "#FFD166";
        private BitmapSource? _thumbnail;
        private BitmapSource? _originalSource;
        private BitmapSource? _inpaintedSource;
        private List<MangaTextBubble> _bubbles = new();

        public string Id { get; } = Guid.NewGuid().ToString("N");
        public string FilePath { get; set; } = string.Empty;

        public string FileName
        {
            get => _fileName;
            set => SetProperty(ref _fileName, value);
        }

        public string Status
        {
            get => _status;
            set
            {
                if (SetProperty(ref _status, value))
                {
                    StatusColor = value switch
                    {
                        "Done" => "#00E5A0",
                        "Translating" => "#00F0FF",
                        "Error" => "#FF5F6D",
                        _ => "#FFD166"
                    };
                }
            }
        }

        public string StatusColor
        {
            get => _statusColor;
            private set => SetProperty(ref _statusColor, value);
        }

        public BitmapSource? Thumbnail
        {
            get => _thumbnail;
            set => SetProperty(ref _thumbnail, value);
        }

        public BitmapSource? OriginalSource
        {
            get => _originalSource;
            set => SetProperty(ref _originalSource, value);
        }

        public BitmapSource? InpaintedSource
        {
            get => _inpaintedSource;
            set => SetProperty(ref _inpaintedSource, value);
        }

        public Bitmap? OriginalBitmap { get; set; }
        public Bitmap? InpaintedBitmap { get; set; }

        public List<MangaTextBubble> Bubbles
        {
            get => _bubbles;
            set => SetProperty(ref _bubbles, value);
        }

        public void Dispose()
        {
            OriginalBitmap?.Dispose();
            OriginalBitmap = null;
            InpaintedBitmap?.Dispose();
            InpaintedBitmap = null;
        }
    }
}
