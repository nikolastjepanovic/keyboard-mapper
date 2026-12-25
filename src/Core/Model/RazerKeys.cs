namespace KeyboardMapper.Core.Model
{
    /// <summary>
    /// Key codes Razer keyboards send (report id 4) while they are in the mode that reports macro keys. In that mode the
    /// keyboard no longer acts on its media keys itself, so they are listed here with the function they normally have.
    /// The codes are the ones the open-source OpenRazer driver documents.
    /// </summary>
    public static class RazerKeys
    {
        public const byte ReportId = 0x04, Fn = 0x01;

        /// <summary>Name printed on the key, or null for an unknown code.</summary>
        public static string Name(byte code)
        {
            if (code >= 0x20 && code <= 0x25) return "M" + (code - 0x1F);
            switch (code)
            {
                case 0x50: return "Volume down";
                case 0x51: return "Volume up";
                case 0x52: return "Mute";
                case 0x53: return "Next track";
                case 0x54: return "Previous track";
                case 0x55: return "Play / pause";
                case 0x60: return "Dial button";
                case 0x63: return "Side button 1";
                case 0x64: return "Side button 2";
                case 0x65: return "Side button 3";
                default: return null;
            }
        }

        /// <summary>Windows virtual key of the function this key has when the keyboard handles it itself; 0 when it has none.</summary>
        public static int DefaultVirtualKey(byte code)
        {
            switch (code)
            {
                case 0x50: return 0xAE; // VK_VOLUME_DOWN
                case 0x51: return 0xAF; // VK_VOLUME_UP
                case 0x52: return 0xAD; // VK_VOLUME_MUTE
                case 0x53: return 0xB0; // VK_MEDIA_NEXT_TRACK
                case 0x54: return 0xB1; // VK_MEDIA_PREV_TRACK
                case 0x55: return 0xB3; // VK_MEDIA_PLAY_PAUSE
                default: return 0;
            }
        }
    }
}
