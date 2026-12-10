using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Security.RightsManagement;
using System.Text;
using System.Threading.Tasks;
using System.Windows;

namespace Task_2.Models
{
    public class TrackItem : INotifyPropertyChanged
    {
        private int _id;
        private bool _isPlaying;

        public event PropertyChangedEventHandler PropertyChanged;

        public int Id
        {
            get => _id;
            set
            {
                if (_id == value) return;
                _id = value;
                OnPropertyChanged();
            }
        }

        public bool IsPlaying
        {
            get => _isPlaying;
            set
            {
                if (_isPlaying == value) return;
                _isPlaying = value;
                OnPropertyChanged();
            }
        }

        //полный путь к треку
        public string Path { get; set; }
        public string  Artist { get; set; }
        public string Album { get; set; }
        public string Title { get; set;}

        public string Duration { get; set; }

        public string BitRate { get; set; }
        public string Khz { get; set; }

        public TrackItem(string path)
        {
            _isPlaying = false;
            Path = path;
            try
            {
                TagLib.File tagFile = TagLib.File.Create(Path);
                Artist = tagFile.Tag.FirstAlbumArtist == null
                    ? string.Join(",", tagFile.Tag.Performers)
                    : tagFile.Tag.FirstAlbumArtist;
                Album = tagFile.Tag.Album;
                Title = tagFile.Tag.Title;
                Duration = tagFile.Properties.Duration.ToString("mm\\:ss");
                BitRate = tagFile.Properties.AudioBitrate.ToString();
                Khz = (tagFile.Properties.AudioSampleRate / 1000).ToString("F1");
            }
            catch (FileNotFoundException ex)
            {
                MessageBox.Show(ex.Message,
                    "Внимание!", MessageBoxButton.OK, MessageBoxImage.Exclamation);
            }
            catch (Exception e)
            {
                MessageBox.Show(e.Message,
                    "Внимание!", MessageBoxButton.OK, MessageBoxImage.Exclamation);
            }
            
        }//Track

        public TrackItem() { }

        /// <summary>
        /// Возвращает копию трека для сериализации с нейтральным состоянием IsPlaying = false.
        /// </summary>
        public TrackItem CloneForPersistence() => new TrackItem
        {
            Id = Id,
            IsPlaying = false,
            Path = Path,
            Artist = Artist,
            Album = Album,
            Title = Title,
            Duration = Duration,
            BitRate = BitRate,
            Khz = Khz
        };

        protected virtual void OnPropertyChanged([CallerMemberName] string propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
       /* public override string ToString() =>$"{Artist} - {Title}                                 {Duration}"  ;*/
        
    }//Track
}//Task_2.Models
