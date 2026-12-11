using System.Collections.Generic;

namespace Task_2.Services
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
        void ShowInfo(string message, string title = "Информация");
        void ShowWarning(string message, string title = "Внимание");
    }
}
