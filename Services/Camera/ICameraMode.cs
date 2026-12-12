using Emgu.CV;

namespace PakClear.Services.Camera
{
    public interface ICameraMode
    {
        string Name { get; }
        string GuideText { get; }
        void OnFrame(Mat frame);
    }
}
