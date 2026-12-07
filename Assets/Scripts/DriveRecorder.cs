using UnityEngine;
#if UNITY_EDITOR
using UnityEditor.Media;
#endif

// Records the main camera to an MP4 in Play mode (editor only).
// Game time advances exactly 1/fps per recorded frame, so the video plays smoothly at real
// speed no matter how long each frame takes to render.
public class DriveRecorder : MonoBehaviour
{
    public int width = 1920, height = 1080, fps = 30;
    public float seconds = 45f;
    public string path = "Captures/drive.mp4";
    public bool stopPlayWhenDone = true;

#if UNITY_EDITOR
    MediaEncoder _enc;
    RenderTexture _rt;
    Texture2D _tex;
    int _frames, _total;
    public bool Done { get; private set; }

    void Start()
    {
        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path));
        Time.captureFramerate = fps;
        _rt = new RenderTexture(width, height, 24);
        _rt.antiAliasing = 4;
        _tex = new Texture2D(width, height, TextureFormat.RGBA32, false);
        var attr = new VideoTrackAttributes
        {
            frameRate = new MediaRational(fps),
            width = (uint)width,
            height = (uint)height,
            includeAlpha = false,
            bitRateMode = UnityEditor.VideoBitrateMode.High
        };
        _enc = new MediaEncoder(path, attr);
        _total = Mathf.RoundToInt(seconds * fps);
    }

    void LateUpdate()
    {
        if (_enc == null) return;
        var cam = Camera.main;
        if (cam == null) return;
        var prev = cam.targetTexture;
        cam.targetTexture = _rt;
        cam.Render();
        cam.targetTexture = prev;
        var active = RenderTexture.active;
        RenderTexture.active = _rt;
        _tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
        _tex.Apply();
        RenderTexture.active = active;
        _enc.AddFrame(_tex);
        if (++_frames >= _total) Finish();
    }

    void Finish()
    {
        if (_enc == null) return;
        _enc.Dispose();
        _enc = null;
        Time.captureFramerate = 0;
        Done = true;
        Debug.Log("DriveRecorder: wrote " + _frames + " frames to " + path);
        if (stopPlayWhenDone) UnityEditor.EditorApplication.isPlaying = false;
    }

    void OnDisable() { Finish(); }

    void OnDestroy()
    {
        if (_rt != null) _rt.Release();
        if (_tex != null) Destroy(_tex);
    }
#endif
}
