using System;
using System.Collections.Specialized;
using Task_4.Models;

namespace Task_4.ViewModels
{
    /// <summary>
    /// ViewModel одной вкладки плейлиста (независимый PlayList, имя, состояние сортировки и признаки активности).
    /// </summary>
    public sealed class PlaylistTabViewModel : ViewModelBase
    {
        private string _name;
        private bool _isSelected;
        private bool _isPlayingTab;
        private bool _canClose;
        private PlaylistSortField? _lastSortField;
        private bool _lastSortDescending;

        public string Id { get; }

        public PlayList PlayList { get; }

        public string Name
        {
            get => _name;
            set
            {
                string normalized = PlaylistTabState.NormalizeTabName(value, _name ?? "Основной");
                if (string.Equals(_name, normalized, StringComparison.Ordinal))
                    return;

                _name = normalized;
                OnPropertyChanged();
                OnPropertyChanged(nameof(TabToolTip));
            }
        }

        public bool IsSelected
        {
            get => _isSelected;
            set => SetProperty(ref _isSelected, value);
        }

        public bool IsPlayingTab
        {
            get => _isPlayingTab;
            set
            {
                if (SetProperty(ref _isPlayingTab, value))
                    OnPropertyChanged(nameof(TabToolTip));
            }
        }

        public bool CanClose
        {
            get => _canClose;
            set => SetProperty(ref _canClose, value);
        }

        public int TrackCount => PlayList.Tracks.Count;

        public PlaylistSortField? LastSortField
        {
            get => _lastSortField;
            set => SetProperty(ref _lastSortField, value);
        }

        public bool LastSortDescending
        {
            get => _lastSortDescending;
            set => SetProperty(ref _lastSortDescending, value);
        }

        public string TabToolTip => IsPlayingTab
            ? $"{Name} ({TrackCount}) — воспроизводится сейчас (двойной клик — переименовать)"
            : $"{Name} ({TrackCount}) (двойной клик — переименовать)";

        public PlaylistTabViewModel(string id, string name, PlayList playList)
        {
            Id = string.IsNullOrWhiteSpace(id) ? Guid.NewGuid().ToString("N") : id.Trim();
            PlayList = playList ?? throw new ArgumentNullException(nameof(playList));
            _name = PlaylistTabState.NormalizeTabName(name, "Основной");

            ((INotifyCollectionChanged)PlayList.Tracks).CollectionChanged += (_, __) =>
            {
                OnPropertyChanged(nameof(TrackCount));
                OnPropertyChanged(nameof(TabToolTip));
            };
        }

        public PlaylistTabState CreatePersistenceState() =>
            new PlaylistTabState(Id, Name, PlayList.CreatePersistenceSnapshot());
    }
}
