using Emgu.CV;

namespace PakClear.Services.Camera
{
    public sealed class KioskIdleMode : ICameraMode
    {
        public string Name => "KioskIdle";
        public string GuideText => string.Empty;

        public void OnFrame(Mat frame)
        {
        }
    }
}
