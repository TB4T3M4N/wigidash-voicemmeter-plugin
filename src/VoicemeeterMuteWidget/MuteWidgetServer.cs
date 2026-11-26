using System;
using System.Collections.Generic;
using System.Drawing;
using WigiDashWidgetFramework;
using WigiDashWidgetFramework.WidgetUtility;

namespace VoicemeeterMuteWidget
{
    /// <summary>
    /// Widget definition (IWidgetObject). WigiDash Manager creates one of these per widget
    /// DLL and asks it to create instances. Pattern from the official samples
    /// (ElmorLabs-WigiDash/ClockWidget and HotkeyWidget).
    /// </summary>
    public class MuteWidgetServer : IWidgetObject
    {
        // ---- Identity (IWidgetBase) ----
        // Same pattern as the samples: the widget GUID is the assembly name (set in the .csproj).
        public Guid Guid => new Guid(GetType().Assembly.GetName().Name);
        public string Name => "Voicemeeter Mute";
        public string Author => "Tyler Bateman";
        public string Website => "https://github.com/TB4T3M4N/wigidash-voicemmeter-plugin";
        public string Description => "Shows and toggles the mute state of a Voicemeeter strip or Macro Button. Stays in sync when the mute changes anywhere else.";
        public Version Version => new Version(1, 0, 0);
        public SdkVersion TargetSdk => WidgetUtility.CurrentSdkVersion;

        public List<WidgetSize> SupportedSizes => new List<WidgetSize>
        {
            new WidgetSize(1, 1),
            new WidgetSize(2, 1),
            new WidgetSize(1, 2),
            new WidgetSize(2, 2)
        };

        public Bitmap PreviewImage => GetWidgetPreview(new WidgetSize(1, 1));

        // ---- IWidgetObject ----
        public IWidgetManager WidgetManager { get; set; }
        public string LastErrorMessage { get; set; }
        public string ResourcePath { get; private set; }

        public Bitmap WidgetThumbnail => GetWidgetPreview(new WidgetSize(1, 1));

        public Bitmap GetWidgetPreview(WidgetSize widgetSize)
        {
            WidgetSize size = widgetSize ?? new WidgetSize(1, 1);
            return MuteRenderer.Render(size.ToSize(), VisualState.Live, "Mic", RenderTheme.FromGlobal(WidgetManager));
        }

        public IWidgetInstance CreateWidgetInstance(WidgetSize widgetSize, Guid instanceGuid)
        {
            return new MuteWidgetInstance(this, widgetSize, instanceGuid);
        }

        public bool RemoveWidgetInstance(Guid instanceGuid)
        {
            // Instances clean up in Dispose(). Nothing to track here.
            return true;
        }

        public WidgetError Load(string resourcePath)
        {
            ResourcePath = resourcePath;
            return WidgetError.NO_ERROR;
        }

        public WidgetError Unload()
        {
            // Make sure the Voicemeeter worker logs out, even if an instance was not disposed.
            VoicemeeterClient.ShutdownAll();
            return WidgetError.NO_ERROR;
        }
    }
}
