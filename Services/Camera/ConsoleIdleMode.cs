using Emgu.CV;

namespace PakClear.Services.Camera
{
    public sealed class ConsoleIdleMode : ICameraMode
    {
        public string Name => "ConsoleIdle";
        public string GuideText => string.Empty;

        public void OnFrame(Mat frame)
        {
        }
    }
}
