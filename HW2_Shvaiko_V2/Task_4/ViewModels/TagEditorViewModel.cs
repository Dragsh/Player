using System;
using System.Windows.Input;
using Task_4.Models;
using Task_4.Properties;

namespace Task_4.ViewModels
{
    /// <summary>
    /// ViewModel модального окна редактирования тегов трека (ID3 / FLAC / M4A / WAV).
    /// </summary>
    public sealed class TagEditorViewModel : ViewModelBase
    {
        private readonly string _filePath;
        private readonly string _formatSummary;
        private string _title;
        private string _artist;
        private string _album;
        private string _year;
        private string _genre;
        private string _validationMessage = string.Empty;

        public TagEditorViewModel(TrackTagEditData initialData)
        {
            if (initialData == null)
                throw new ArgumentNullException(nameof(initialData));

            _filePath = initialData.FilePath;
            _formatSummary = initialData.FormatSummary;
            FileName = initialData.FileName;
            _title = initialData.Title;
            _artist = initialData.Artist;
            _album = initialData.Album;
            _year = initialData.Year;
            _genre = initialData.Genre;

            SaveCommand = new RelayCommand(ExecuteSave, () => CanSave);
            CancelCommand = new RelayCommand(() => CloseRequested?.Invoke(this, false));

            Validate();
        }

        public event EventHandler<bool> CloseRequested;

        public string DialogTitle => Resources.TagEditorDialogTitle;

        public string FilePath => _filePath;

        public string FileName { get; }

        public string FormatSummary => _formatSummary;

        public bool HasFormatSummary => !string.IsNullOrWhiteSpace(_formatSummary);

        public string Title
        {
            get => _title;
            set => SetProperty(ref _title, value ?? string.Empty);
        }

        public string Artist
        {
            get => _artist;
            set => SetProperty(ref _artist, value ?? string.Empty);
        }

        public string Album
        {
            get => _album;
            set => SetProperty(ref _album, value ?? string.Empty);
        }

        public string Year
        {
            get => _year;
            set
            {
                if (SetProperty(ref _year, value ?? string.Empty))
                    Validate();
            }
        }

        public string Genre
        {
            get => _genre;
            set => SetProperty(ref _genre, value ?? string.Empty);
        }

        public string ValidationMessage
        {
            get => _validationMessage;
            private set
            {
                if (SetProperty(ref _validationMessage, value ?? string.Empty))
                {
                    OnPropertyChanged(nameof(HasValidationError));
                    OnPropertyChanged(nameof(CanSave));
                    (SaveCommand as RelayCommand)?.RaiseCanExecuteChanged();
                }
            }
        }

        public bool HasValidationError => !string.IsNullOrWhiteSpace(_validationMessage);

        public bool CanSave => !HasValidationError;

        public ICommand SaveCommand { get; }

        public ICommand CancelCommand { get; }

        public TrackTagEditData Result { get; private set; }

        public TrackTagEditData BuildResult()
        {
            return new TrackTagEditData(
                _filePath,
                _title,
                _artist,
                _album,
                _year,
                _genre,
                _formatSummary).Normalize();
        }

        private void Validate()
        {
            if (!TrackTagEditData.TryValidateYear(_year, out _))
                ValidationMessage = Resources.TagEditorInvalidYearMessage;
            else
                ValidationMessage = string.Empty;
        }

        private void ExecuteSave()
        {
            Validate();
            if (!CanSave)
                return;

            Result = BuildResult();
            CloseRequested?.Invoke(this, true);
        }
    }
}
