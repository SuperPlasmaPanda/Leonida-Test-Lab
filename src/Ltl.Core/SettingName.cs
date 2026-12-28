// What a setting's name means, in one place: builds call the same setting by different names. Patterns for a name with or without its
// prefix (LARP_FRAME_CAP, FRAME_CAP). Everything that shows, checks or changes a setting asks here, so one part of the Lab never
// takes a name for a frame cap that another part doesn't know.
namespace Ltl
{
    static class SettingName
    {
        public static readonly string[] Caps = { "FRAME_RATE", "FRAME_CAP", "FPS_LIMIT", "FPS_CAP", "MAX_FPS" }, Scales = { "UPSCALER_SCALE", "RENDER_SCALE", "RESOLUTION_SCALE" };
        public const string CapWords = "(FRAME_RATE|FRAME_CAP|FPS_LIMIT|FPS_CAP|MAX_FPS)";   // (the same as Caps, for a pattern)
        public const string Cap = CapWords + "$", Upscaler = "(^|_)UPSCALER$", Blur = "MOTION_BLUR$|(^|_)BLUR$";
        public const string Scale = "^" + SettingsInfo.OfThePicture + ".*(UPSCALER_SCALE|RENDER_SCALE|RESOLUTION_SCALE)$";   // (how big the game draws before the upscaler)
        public const string Resolution = "^" + SettingsInfo.OfThePicture + "(.*_)?RESOLUTION$";
    }
}
