using System.Collections.Generic;
using Task_3.Models;

namespace Task_3.Services
{
    /// <summary>
    /// Абстракция файловых диалогов и пользовательских уведомлений.
    /// </summary>
    public interface IDialogService
    {
        IReadOnlyList<string> PickAudioFiles();
        string PickFolder();
        string PickSavePlaylistFile(string defaultFileName = "playlist");
        string PickOpenPlaylistFile();
        TrackTagEditData EditTrackTags(TrackTagEditData initialData);
        void ShowInfo(string message, string title = "Информация");
        void ShowWarning(string message, string title = "Внимание");
    }
}
