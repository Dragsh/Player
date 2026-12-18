namespace Task_3.Models
{
    /// <summary>
    /// Действия плеера, доступные через глобальные системные горячие клавиши.
    /// </summary>
    public enum GlobalHotkeyAction
    {
        PlayPause = 0,
        NextTrack = 1,
        PreviousTrack = 2,
        Stop = 3,
        VolumeUp = 4,
        VolumeDown = 5,
        ToggleMute = 6,
        ToggleWindowVisibility = 7
    }
}
