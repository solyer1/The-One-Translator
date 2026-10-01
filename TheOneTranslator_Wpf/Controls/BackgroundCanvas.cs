using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using TheOneTranslator.Models;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;

namespace TheOneTranslator.Controls
{
    public class BackgroundCanvas : FrameworkElement
    {
        private class Particle
        {
            public double X { get; set; }
            public double Y { get; set; }
            public double Vx { get; set; }
            public double Vy { get; set; }
            public double Size { get; set; }
            public double Alpha { get; set; }
            public Color Color { get; set; }
        }

        private class Star
        {
            public double X { get; set; }
            public double Y { get; set; }
            public double Size { get; set; }
            public double Phase { get; set; }
        }

        private class RainDrop
        {
            public double X { get; set; }
            public double Y { get; set; }
            public double Speed { get; set; }
            public double Length { get; set; }
            public double Alpha { get; set; }
            public double Thickness { get; set; }
            public Color Color { get; set; }
        }

        private class Ember
        {
            public double X { get; set; }
            public double Y { get; set; }
            public double Vx { get; set; }
            public double Vy { get; set; }
            public double Size { get; set; }
            public double Alpha { get; set; }
            public double Phase { get; set; }
            public Color Color { get; set; }
        }

        private class Ripple
        {
            public double X { get; set; }
            public double Y { get; set; }
            public double Radius { get; set; }
            public double MaxRadius { get; set; }
            public double Alpha { get; set; }
            public Color Color { get; set; }
        }

        private readonly List<Particle> _particles = new();
        private readonly List<Star> _stars = new();
        private readonly List<RainDrop> _rainDrops = new();
        private readonly List<Ember> _embers = new();
        private readonly List<Ripple> _ripples = new();
        private double _lightningTimer = 0;
        private double _lightningFlash = 0;
        private readonly List<Point> _lightningPoints = new();
        private readonly Random _rand = new();

        private double _animationTime = 0;
        private ThemeSettings _theme = new();
        private Dictionary<string, Dictionary<string, object>> _customPresets = new();
        private bool _isRunning = true;

        private BitmapImage? _cachedBgImage = null;
        private string _cachedBgImagePath = "";
        private readonly Dictionary<int, Brush> _particleBrushCache = new();

        // Main Car dynamic lane switching state
        private double _mainCarTargetLane = 0.5; // -1.0 = Left Lane, +1.0 = Right Lane
        private double _mainCarCurrentLane = 0.5;
        private double _laneChangeStart = 0.5;
        private double _laneChangeProgress = 1.0;
        private double _nextLaneSwitchTime = 4.0;

        // Traffic / Drive-by car state
        private double _trafficProgress = -1.0; // -1.0 = inactive, 0.0 to 1.0 = active
        private double _nextTrafficTime = 3.5;
        private int _trafficType = 0; // 0 = Oncoming, 1 = Overtaking
        private double _trafficLane = -1.0; // -1.0 = Left Lane, +1.0 = Right Lane

        // Roadside Vaporwave Palm Tree state
        private class RoadsidePalmTree
        {
            public double Z { get; set; }            // Distance along highway (Zmax down to Zmin)
            public double Side { get; set; }         // -1.0 = Left terrain, +1.0 = Right terrain
            public double WorldX { get; set; }       // Fixed 3D world lateral offset from center road
            public double ScaleVar { get; set; }     // Random scale variation
            public double HeightVar { get; set; }    // Height variation factor
            public double Lean { get; set; }         // Trunk lean factor (strictly outward away from road)
            public int Palette { get; set; }         // 0 = Neon Pink highlight, 1 = Neon Cyan highlight
        }
        private readonly List<RoadsidePalmTree> _palmTrees = new();
        private double _nextPalmTreeTime = 4.0;

        // Real-time audio visualizer data buffers
        private readonly float[] _soundWaveBands = new float[TheOneTranslator.Services.AudioVisualizerService.BandCount];
        private readonly float[] _soundWaveWaveform = new float[TheOneTranslator.Services.AudioVisualizerService.WaveformSamples];
        private static readonly Typeface _soundWaveTypeface = new(new FontFamily("Segoe UI, Consolas, sans-serif"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        private static readonly Brush _soundWaveTextBrush;

        // Cached frozen pens & brushes for Sound Wave (Zero-allocation GPU hardware acceleration)
        private static readonly Brush _soundWaveBgBrush;
        private static readonly Pen _soundWaveGridPen;
        private static readonly Pen _soundWaveCrossPen;
        private static readonly Brush _soundWaveBarBrush;
        private static readonly Pen _wave3Pen;
        private static readonly Pen _wave2GlowPen;
        private static readonly Pen _wave2MidPen;
        private static readonly Pen _wave2CorePen;
        private static readonly Pen _wave1GlowPen;
        private static readonly Pen _wave1MidPen;
        private static readonly Pen _wave1CorePen;

        // Cached frozen pens & brushes for Retro Sun & Slits
        private static readonly Brush _slitCutBrush;
        private static readonly Pen _slitHeatEdgePen;
        private static readonly Pen _sunRimPen;

        // Cached frozen pens & brushes for Vaporwave Highway & Car
        private static readonly Brush _roadTarmacBrush;
        private static readonly Pen _roadOuterGlowPen;
        private static readonly Pen _roadCorePen;
        private static readonly Pen _terrainRayPen;
        private static readonly Brush _carTireBrush;
        private static readonly Brush _carBodyBrush;
        private static readonly Pen _carPinkEdgePen;
        private static readonly Pen _carCyanEdgePen;
        private static readonly Brush _carWindowBrush;
        private static readonly Pen _carLouverPen;
        private static readonly Pen _carTailGlowPen;
        private static readonly Pen _carTailMidPen;
        private static readonly Pen _carTailCorePen;
        private static readonly Pen _carExhaustPen;
        private static readonly Brush _carFlameBrush;
        private static readonly Brush _carUnderglowBrush;

        // Traffic & Blinker pens/brushes
        private static readonly Brush _trafficHeadlightBrush;
        private static readonly Brush _trafficCyanBodyBrush;
        private static readonly Pen _trafficCyanEdgePen;
        private static readonly Brush _blinkerBrush;
        private static readonly Brush _carBrakeClusterBrush;
        private static readonly Pen _carWingPylonPen;
        private static readonly Pen _diffuserFinPen;

        // Roadside Palm Tree pens & brushes
        private static readonly Brush _palmTrunkBrush;
        private static readonly Brush _palmFrondBrush;
        private static readonly Pen _palmPinkPen;
        private static readonly Pen _palmCyanPen;
        private static readonly Pen _palmPinkGlowPen;
        private static readonly Pen _palmCyanGlowPen;
        private static readonly (double Angle, double Len, double Droop, double Bulge)[] _palmFrondConfigs;

        static BackgroundCanvas()
        {
            _soundWaveTextBrush = new SolidColorBrush(Color.FromArgb(170, 0, 240, 255));
            _soundWaveTextBrush.Freeze();

            _soundWaveBgBrush = new SolidColorBrush(Color.FromRgb(4, 8, 14));
            _soundWaveBgBrush.Freeze();

            _soundWaveGridPen = new Pen(new SolidColorBrush(Color.FromArgb(32, 26, 159, 192)), 1);
            _soundWaveGridPen.Freeze();

            _soundWaveCrossPen = new Pen(new SolidColorBrush(Color.FromArgb(85, 26, 159, 192)), 1.5);
            _soundWaveCrossPen.Freeze();

            _soundWaveBarBrush = new LinearGradientBrush(
                Color.FromArgb(140, 0, 240, 255),
                Color.FromArgb(40, 255, 42, 133),
                new Point(0, 0), new Point(0, 1));
            _soundWaveBarBrush.Freeze();

            _wave3Pen = new Pen(new SolidColorBrush(Color.FromArgb(140, 0, 229, 160)), 2.0);
            _wave3Pen.Freeze();

            _wave2GlowPen = new Pen(new SolidColorBrush(Color.FromArgb(50, 255, 42, 133)), 7.0);
            _wave2GlowPen.Freeze();

            _wave2MidPen = new Pen(new SolidColorBrush(Color.FromArgb(180, 255, 42, 133)), 2.8);
            _wave2MidPen.Freeze();

            _wave2CorePen = new Pen(new SolidColorBrush(Color.FromArgb(240, 255, 220, 240)), 1.2);
            _wave2CorePen.Freeze();

            _wave1GlowPen = new Pen(new SolidColorBrush(Color.FromArgb(50, 0, 240, 255)), 8.0);
            _wave1GlowPen.Freeze();

            _wave1MidPen = new Pen(new SolidColorBrush(Color.FromArgb(190, 0, 240, 255)), 3.0);
            _wave1MidPen.Freeze();

            _wave1CorePen = new Pen(new SolidColorBrush(Color.FromArgb(250, 240, 255, 255)), 1.3);
            _wave1CorePen.Freeze();

            _slitCutBrush = new SolidColorBrush(Color.FromRgb(14, 2, 28));
            _slitCutBrush.Freeze();

            _slitHeatEdgePen = new Pen(new SolidColorBrush(Color.FromArgb(200, 255, 180, 80)), 1.2);
            _slitHeatEdgePen.Freeze();

            _sunRimPen = new Pen(new SolidColorBrush(Color.FromArgb(170, 255, 190, 240)), 1.5);
            _sunRimPen.Freeze();

            _roadTarmacBrush = new LinearGradientBrush(
                new GradientStopCollection
                {
                    new GradientStop(Color.FromRgb(16, 4, 30), 0.0),
                    new GradientStop(Color.FromRgb(8, 1, 16), 0.5),
                    new GradientStop(Color.FromRgb(4, 0, 10), 1.0)
                },
                new Point(0.5, 0), new Point(0.5, 1));
            _roadTarmacBrush.Freeze();

            _roadOuterGlowPen = new Pen(new SolidColorBrush(Color.FromArgb(75, 0, 240, 255)), 5.0);
            _roadOuterGlowPen.Freeze();

            _roadCorePen = new Pen(new SolidColorBrush(Color.FromArgb(240, 0, 255, 255)), 1.8);
            _roadCorePen.Freeze();

            _terrainRayPen = new Pen(new SolidColorBrush(Color.FromArgb(130, 220, 0, 255)), 1.2);
            _terrainRayPen.Freeze();

            _carTireBrush = new SolidColorBrush(Color.FromRgb(10, 6, 16));
            _carTireBrush.Freeze();

            _carBodyBrush = new LinearGradientBrush(
                new GradientStopCollection
                {
                    new GradientStop(Color.FromRgb(34, 12, 54), 0.0),
                    new GradientStop(Color.FromRgb(16, 5, 28), 1.0)
                },
                new Point(0.5, 0), new Point(0.5, 1));
            _carBodyBrush.Freeze();

            _carPinkEdgePen = new Pen(new SolidColorBrush(Color.FromArgb(200, 255, 42, 133)), 1.2);
            _carPinkEdgePen.Freeze();

            _carCyanEdgePen = new Pen(new SolidColorBrush(Color.FromArgb(220, 0, 255, 255)), 1.2);
            _carCyanEdgePen.Freeze();

            _carWindowBrush = new SolidColorBrush(Color.FromRgb(12, 4, 22));
            _carWindowBrush.Freeze();

            _carLouverPen = new Pen(new SolidColorBrush(Color.FromArgb(240, 255, 42, 133)), 1.4);
            _carLouverPen.Freeze();

            _carTailGlowPen = new Pen(new SolidColorBrush(Color.FromArgb(90, 255, 10, 80)), 5.5);
            _carTailGlowPen.Freeze();

            _carTailMidPen = new Pen(new SolidColorBrush(Color.FromArgb(240, 255, 30, 60)), 2.4);
            _carTailMidPen.Freeze();

            _carTailCorePen = new Pen(new SolidColorBrush(Color.FromArgb(255, 255, 220, 230)), 1.0);
            _carTailCorePen.Freeze();

            _carExhaustPen = new Pen(new SolidColorBrush(Color.FromArgb(180, 160, 180, 200)), 1.0);
            _carExhaustPen.Freeze();

            _carFlameBrush = new SolidColorBrush(Color.FromArgb(220, 0, 240, 255));
            _carFlameBrush.Freeze();

            var underglow = new RadialGradientBrush(Color.FromArgb(120, 255, 0, 140), Color.FromArgb(0, 255, 0, 140))
            {
                MappingMode = BrushMappingMode.RelativeToBoundingBox
            };
            underglow.Freeze();
            _carUnderglowBrush = underglow;

            var hlBrush = new RadialGradientBrush(Color.FromArgb(240, 255, 250, 180), Color.FromArgb(0, 255, 250, 180))
            {
                MappingMode = BrushMappingMode.RelativeToBoundingBox
            };
            hlBrush.Freeze();
            _trafficHeadlightBrush = hlBrush;

            _trafficCyanBodyBrush = new LinearGradientBrush(
                new GradientStopCollection
                {
                    new GradientStop(Color.FromRgb(0, 180, 230), 0.0),
                    new GradientStop(Color.FromRgb(0, 45, 90), 1.0)
                },
                new Point(0.5, 0), new Point(0.5, 1));
            _trafficCyanBodyBrush.Freeze();

            _trafficCyanEdgePen = new Pen(new SolidColorBrush(Color.FromArgb(240, 0, 255, 255)), 1.2);
            _trafficCyanEdgePen.Freeze();

            _blinkerBrush = new SolidColorBrush(Color.FromRgb(255, 190, 10));
            _blinkerBrush.Freeze();

            _carBrakeClusterBrush = new SolidColorBrush(Color.FromArgb(240, 255, 30, 70));
            _carBrakeClusterBrush.Freeze();

            _carWingPylonPen = new Pen(new SolidColorBrush(Color.FromArgb(220, 255, 42, 133)), 1.4);
            _carWingPylonPen.Freeze();

            _diffuserFinPen = new Pen(new SolidColorBrush(Color.FromArgb(190, 0, 240, 255)), 1.0);
            _diffuserFinPen.Freeze();

            // Palm Tree resources
            _palmTrunkBrush = new SolidColorBrush(Color.FromRgb(14, 4, 26));
            _palmTrunkBrush.Freeze();

            _palmFrondBrush = new SolidColorBrush(Color.FromRgb(18, 5, 32));
            _palmFrondBrush.Freeze();

            _palmPinkPen = new Pen(new SolidColorBrush(Color.FromArgb(235, 255, 42, 133)), 1.2);
            _palmPinkPen.Freeze();

            _palmCyanPen = new Pen(new SolidColorBrush(Color.FromArgb(235, 0, 240, 255)), 1.2);
            _palmCyanPen.Freeze();

            _palmPinkGlowPen = new Pen(new SolidColorBrush(Color.FromArgb(70, 255, 42, 133)), 3.5);
            _palmPinkGlowPen.Freeze();

            _palmCyanGlowPen = new Pen(new SolidColorBrush(Color.FromArgb(70, 0, 240, 255)), 3.5);
            _palmCyanGlowPen.Freeze();

            _palmFrondConfigs = new (double Angle, double Len, double Droop, double Bulge)[]
            {
                (-165.0, 100.0, 36.0, 16.0), // Far left low droop
                (-140.0, 122.0, 28.0, 18.0), // Mid-low left arch
                (-115.0, 138.0, 18.0, 20.0), // High left arch
                ( -90.0, 145.0, 14.0, 21.0), // Crown center apex
                ( -65.0, 138.0, 18.0, 20.0), // High right arch
                ( -40.0, 122.0, 28.0, 18.0), // Mid-low right arch
                ( -15.0, 100.0, 36.0, 16.0), // Far right low droop
                ( -80.0, 114.0, 42.0, 18.0)  // Front drooping center
            };
        }

        public BackgroundCanvas()
        {
            Loaded += (s, e) =>
            {
                CompositionTarget.Rendering += OnRendering;
                CheckAndStartAudioVisualizer();
            };
            Unloaded += (s, e) =>
            {
                CompositionTarget.Rendering -= OnRendering;
                TheOneTranslator.Services.AudioVisualizerService.Instance.Stop();
            };
        }

        private void CheckAndStartAudioVisualizer()
        {
            string preset = _theme.BackgroundPreset ?? "Deep Space";
            bool isSoundWave = (preset == "Sound Wave" || (_theme.CustomBgEnabled && _customPresets.TryGetValue(preset, out var cp) && cp.TryGetValue("type", out var t) && t?.ToString() == "waves"))
                               && string.IsNullOrWhiteSpace(_cachedBgImagePath);

            if (isSoundWave && _theme.FxOverlayEnabled && _isRunning)
            {
                TheOneTranslator.Services.AudioVisualizerService.Instance.Start();
            }
            else
            {
                TheOneTranslator.Services.AudioVisualizerService.Instance.Stop();
            }
        }

        public void UpdateTheme(ThemeSettings theme, Dictionary<string, Dictionary<string, object>>? customPresets = null)
        {
            _theme = theme;
            if (customPresets != null)
            {
                _customPresets = customPresets;
            }

            CheckAndStartAudioVisualizer();

            // Invalidate or reload image cache if image path changed
            if (_theme.BgImagePath != _cachedBgImagePath)
            {
                _cachedBgImagePath = _theme.BgImagePath ?? "";
                _cachedBgImage = null;
                if (!string.IsNullOrWhiteSpace(_cachedBgImagePath) && File.Exists(_cachedBgImagePath))
                {
                    try
                    {
                        var bmp = new BitmapImage();
                        bmp.BeginInit();
                        bmp.UriSource = new Uri(_cachedBgImagePath, UriKind.Absolute);
                        bmp.CacheOption = BitmapCacheOption.OnLoad;
                        bmp.EndInit();
                        bmp.Freeze();
                        _cachedBgImage = bmp;
                    }
                    catch { _cachedBgImage = null; }
                }
            }

            _particles.Clear();
            _stars.Clear();
            _palmTrees.Clear();
            _rainDrops.Clear();
            _embers.Clear();
            _ripples.Clear();
            _lightningFlash = 0;
            _trafficProgress = -1.0;
            InvalidateVisual();
        }

        private void OnRendering(object? sender, EventArgs e)
        {
            if (!_isRunning || ActualWidth < 10 || ActualHeight < 10) return;
            if (!_theme.FxOverlayEnabled) return;

            string preset = _theme.BackgroundPreset ?? "Deep Space";
            if ((preset == "Solid Dark" || preset == "Solid Gradient") && !_theme.CustomBgEnabled && string.IsNullOrWhiteSpace(_theme.BgImagePath))
            {
                return; // static solid, no redraw needed
            }

            _animationTime += 0.016 * Math.Max(_theme.BgAnimSpeed, 0.1);
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            base.OnRender(dc);

            double w = ActualWidth;
            double h = ActualHeight;
            if (w < 1 || h < 1) return;

            // 1. User Image Background
            if (_cachedBgImage != null)
            {
                DrawImageBackground(dc, w, h);
                return;
            }

            // 2. Custom Gradient Override
            if (_theme.CustomBgEnabled)
            {
                DrawCustomBackground(dc, w, h);
                return;
            }

            // 3. Built-in or Custom Presets
            string preset = _theme.BackgroundPreset ?? "Deep Space";

            // Check if preset is in CustomPresets
            if (_customPresets != null && _customPresets.TryGetValue(preset, out var customDef))
            {
                string cType = customDef.TryGetValue("type", out var tObj) ? tObj?.ToString() ?? "particles" : "particles";
                switch (cType)
                {
                    case "rainy_forest":
                        DrawRainyForest(dc, w, h, customDef);
                        return;
                    case "stormy_night":
                        DrawStormyNight(dc, w, h, customDef);
                        return;
                    case "cyberpunk_tokyo":
                        DrawCyberpunkTokyoRain(dc, w, h, customDef);
                        return;
                    case "vaporwave":
                        DrawVaporwave(dc, w, h);
                        return;
                    case "waves":
                        DrawSoundWave(dc, w, h);
                        return;
                    case "grid":
                        DrawGrid(dc, w, h);
                        return;
                    case "gradient_mesh":
                        DrawGradientMesh(dc, w, h);
                        return;
                    case "solid":
                        dc.DrawRectangle(new SolidColorBrush(GetColorOrFallback(customDef, "bg_start", _theme.Bg ?? "#0F0F1A")), null, new Rect(0, 0, w, h));
                        return;
                    case "solid_gradient":
                        var cGrad = new LinearGradientBrush(
                            GetColorOrFallback(customDef, "bg_start", "#050510"),
                            GetColorOrFallback(customDef, "bg_end", "#0A0A25"),
                            new Point(0, 0), new Point(0, 1));
                        dc.DrawRectangle(cGrad, null, new Rect(0, 0, w, h));
                        return;
                    default:
                        DrawParticles(dc, w, h);
                        return;
                }
            }

            switch (preset)
            {
                case "Vaporwave":
                    DrawVaporwave(dc, w, h);
                    break;
                case "Sound Wave":
                    DrawSoundWave(dc, w, h);
                    break;
                case "Aurora Borealis":
                case "Aurora":
                    DrawAuroraBorealis(dc, w, h);
                    break;
                case "Grid":
                case "Animated Grid":
                    DrawGrid(dc, w, h);
                    break;
                case "Rainy Forest":
                case "Rain Forest":
                    DrawRainyForest(dc, w, h);
                    break;
                case "Stormy Night":
                case "Stormy Night (Comfy Home)":
                case "Comfy Storm":
                    DrawStormyNight(dc, w, h);
                    break;
                case "Cyberpunk Tokyo Rain":
                case "Cyberpunk Rain":
                case "Neo Tokyo":
                    DrawCyberpunkTokyoRain(dc, w, h);
                    break;
                case "Solid Dark":
                    dc.DrawRectangle(new SolidColorBrush((Color)ColorConverter.ConvertFromString(_theme.Bg ?? "#0F0F1A")), null, new Rect(0, 0, w, h));
                    break;
                case "Solid Gradient":
                    var grad = new LinearGradientBrush(
                        (Color)ColorConverter.ConvertFromString(_theme.Bg ?? "#0A0520"),
                        (Color)ColorConverter.ConvertFromString(_theme.Bg2 ?? "#1A1A4E"),
                        new Point(0, 0), new Point(0, 1));
                    dc.DrawRectangle(grad, null, new Rect(0, 0, w, h));
                    break;
                default: // Deep Space / Particles
                    DrawParticles(dc, w, h);
                    break;
            }
        }

        private Color GetColorOrFallback(Dictionary<string, object> dict, string key, string fallbackHex)
        {
            if (dict.TryGetValue(key, out var val) && val is string s && !string.IsNullOrWhiteSpace(s))
            {
                try { return (Color)ColorConverter.ConvertFromString(s); } catch { }
            }
            try { return (Color)ColorConverter.ConvertFromString(fallbackHex); } catch { }
            return Color.FromRgb(15, 15, 26);
        }

        private void DrawImageBackground(DrawingContext dc, double w, double h)
        {
            if (_cachedBgImage != null)
            {
                dc.DrawImage(_cachedBgImage, new Rect(0, 0, w, h));
                // Dark tint overlay so text and controls remain ultra readable
                var overlay = new SolidColorBrush(Color.FromArgb(145, 10, 10, 20));
                dc.DrawRectangle(overlay, null, new Rect(0, 0, w, h));

                if (_theme.FxOverlayEnabled)
                {
                    DrawFloatingParticles(dc, w, h, Color.FromRgb(108, 99, 255), Color.FromRgb(0, 229, 160));
                }
            }
        }

        private void DrawCustomBackground(DrawingContext dc, double w, double h)
        {
            string startHex = _theme.CustomBgStart ?? "#050510";
            string endHex = _theme.CustomBgEnd ?? "#0A0A25";

            Color cStart = Color.FromRgb(5, 5, 16);
            Color cEnd = Color.FromRgb(10, 10, 37);
            try { cStart = (Color)ColorConverter.ConvertFromString(startHex); } catch { }
            try { cEnd = (Color)ColorConverter.ConvertFromString(endHex); } catch { }

            if (_theme.CustomBgGradient)
            {
                var grad = new LinearGradientBrush(cStart, cEnd, new Point(0, 0), new Point(0, 1));
                dc.DrawRectangle(grad, null, new Rect(0, 0, w, h));
            }
            else
            {
                dc.DrawRectangle(new SolidColorBrush(cStart), null, new Rect(0, 0, w, h));
            }

            if (_theme.FxOverlayEnabled)
            {
                DrawFloatingParticles(dc, w, h, cStart, cEnd);
            }
        }

        private void DrawGradientMesh(DrawingContext dc, double w, double h)
        {
            var baseGrad = new LinearGradientBrush(
                Color.FromRgb(10, 5, 25),
                Color.FromRgb(20, 10, 45),
                new Point(0, 0), new Point(1, 1));
            dc.DrawRectangle(baseGrad, null, new Rect(0, 0, w, h));

            double r1 = Math.Min(w, h) * 0.45;
            double cx1 = w * 0.25 + Math.Sin(_animationTime * 0.8) * (w * 0.1);
            double cy1 = h * 0.35 + Math.Cos(_animationTime * 0.6) * (h * 0.1);
            var radial1 = new RadialGradientBrush(Color.FromArgb(90, 108, 99, 255), Color.FromArgb(0, 108, 99, 255));
            dc.DrawEllipse(radial1, null, new Point(cx1, cy1), r1, r1);

            double r2 = Math.Min(w, h) * 0.40;
            double cx2 = w * 0.75 + Math.Cos(_animationTime * 0.7) * (w * 0.1);
            double cy2 = h * 0.45 + Math.Sin(_animationTime * 0.9) * (h * 0.1);
            var radial2 = new RadialGradientBrush(Color.FromArgb(70, 0, 229, 160), Color.FromArgb(0, 0, 229, 160));
            dc.DrawEllipse(radial2, null, new Point(cx2, cy2), r2, r2);

            double r3 = Math.Min(w, h) * 0.35;
            double cx3 = w * 0.50 + Math.Sin(_animationTime * 1.1) * (w * 0.15);
            double cy3 = h * 0.75 + Math.Cos(_animationTime * 0.8) * (h * 0.1);
            var radial3 = new RadialGradientBrush(Color.FromArgb(70, 255, 95, 109), Color.FromArgb(0, 255, 95, 109));
            dc.DrawEllipse(radial3, null, new Point(cx3, cy3), r3, r3);

            if (_theme.FxOverlayEnabled)
            {
                DrawFloatingParticles(dc, w, h, Color.FromRgb(108, 99, 255), Color.FromRgb(0, 229, 160));
            }
        }

        private void DrawVaporwave(DrawingContext dc, double w, double h)
        {
            // 1. Sky gradient - deep twilight void into glowing neon sunset
            var skyGrad = new LinearGradientBrush(
                new GradientStopCollection
                {
                    new GradientStop(Color.FromRgb(6, 2, 18), 0.0),
                    new GradientStop(Color.FromRgb(28, 0, 48), 0.35),
                    new GradientStop(Color.FromRgb(70, 8, 65), 0.54)
                },
                new Point(0, 0), new Point(0, 0.54));
            dc.DrawRectangle(skyGrad, null, new Rect(0, 0, w, h));

            double horizon = h * 0.54;

            // 2. Multi-colored Twinkling Stars
            if (_stars.Count < 70)
            {
                for (int i = 0; i < 70; i++)
                {
                    _stars.Add(new Star
                    {
                        X = _rand.NextDouble() * w,
                        Y = _rand.NextDouble() * horizon * 0.92,
                        Size = _rand.NextDouble() * 2.2 + 0.6,
                        Phase = _rand.NextDouble() * Math.PI * 2
                    });
                }
            }

            foreach (var star in _stars)
            {
                double twinkle = 0.35 + 0.65 * Math.Sin(_animationTime * 2.2 + star.Phase);
                byte alpha = (byte)Math.Clamp(twinkle * 255, 40, 255);
                Color sCol = (star.Phase > Math.PI) ? Color.FromArgb(alpha, 0, 255, 255) : Color.FromArgb(alpha, 255, 110, 199);
                dc.DrawRectangle(new SolidColorBrush(sCol), null, new Rect(star.X, star.Y, star.Size, star.Size));
            }

            // 3. Epic Glowing Retro Synthwave Sun
            double sunRadius = Math.Min(w, h) * 0.18;
            double sunCx = w * 0.78;
            double sunCy = horizon * 0.58;

            DrawEnhancedRetroSun(dc, sunCx, sunCy, sunRadius, horizon);

            // 4. Synthwave Mountain Silhouette along horizon
            DrawVaporwaveMountains(dc, w, horizon);

            // 5. 3D Perspective Grid Floor
            var floorBrush = new LinearGradientBrush(
                Color.FromRgb(14, 2, 28),
                Color.FromRgb(4, 1, 10),
                new Point(0, 0), new Point(0, 1));
            dc.DrawRectangle(floorBrush, null, new Rect(0, horizon, w, h - horizon));

            double floorH = h - horizon;

            // 5b. Soft Specular Sun Reflection Trail on Floor (Smooth Radial Falloff, Zero Square Edges)
            byte reflAlpha = (byte)(110 + 25 * Math.Sin(_animationTime * 3.0));
            var reflBrush = new RadialGradientBrush(
                new GradientStopCollection
                {
                    new GradientStop(Color.FromArgb(reflAlpha, 255, 215, 95), 0.0),    // Intense golden specular center at horizon
                    new GradientStop(Color.FromArgb((byte)(reflAlpha * 0.7), 255, 55, 140), 0.28), // Vibrant neon pink dispersion
                    new GradientStop(Color.FromArgb((byte)(reflAlpha * 0.3), 160, 20, 130), 0.58), // Ambient synthwave magenta
                    new GradientStop(Color.FromArgb(0, 14, 2, 28), 1.0)                 // Completely transparent - seamless falloff!
                })
            {
                Center = new Point(sunCx, horizon),
                GradientOrigin = new Point(sunCx, horizon),
                RadiusX = sunRadius * 2.2,
                RadiusY = floorH * 0.90,
                MappingMode = BrushMappingMode.Absolute
            };
            reflBrush.Freeze();
            dc.DrawRectangle(reflBrush, null, new Rect(0, horizon, w, floorH));

            // 6. Vanishing Point & Retro Highway Setup
            double vpX = w / 2;
            double roadTopW = Math.Max(24, w * 0.035);
            double roadBottomW = Math.Min(w * 0.38, 420);

            var roadTopL = new Point(vpX - roadTopW / 2, horizon);
            var roadTopR = new Point(vpX + roadTopW / 2, horizon);
            var roadBottomL = new Point(vpX - roadBottomW / 2, h);
            var roadBottomR = new Point(vpX + roadBottomW / 2, h);

            // 6a. Side Terrain Perspective Rays (Drawn FIRST on side terrain ONLY - Zero intersection with road)
            int sideRays = 8;
            for (int i = 0; i < sideRays; i++)
            {
                double bX = (roadBottomL.X - 12) * (i / (double)(sideRays - 1));
                dc.DrawLine(_terrainRayPen, new Point(roadTopL.X - 4, horizon), new Point(bX, h));
            }
            for (int i = 0; i < sideRays; i++)
            {
                double bX = (roadBottomR.X + 12) + (w - roadBottomR.X - 12) * (i / (double)(sideRays - 1));
                dc.DrawLine(_terrainRayPen, new Point(roadTopR.X + 4, horizon), new Point(bX, h));
            }

            // 6b. Road Surface (Pristine Solid Tarmac - completely clean with ZERO lines crossing it)
            var roadGeo = new StreamGeometry();
            using (var ctx = roadGeo.Open())
            {
                ctx.BeginFigure(roadTopL, true, true);
                ctx.LineTo(roadTopR, true, false);
                ctx.LineTo(roadBottomR, true, false);
                ctx.LineTo(roadBottomL, true, false);
            }
            roadGeo.Freeze();
            dc.DrawGeometry(_roadTarmacBrush, null, roadGeo);

            // 6c. Neon Blue Road Edges / Shoulders ("The blue line is road")
            dc.DrawLine(_roadOuterGlowPen, roadTopL, roadBottomL);
            dc.DrawLine(_roadCorePen, roadTopL, roadBottomL);
            dc.DrawLine(_roadOuterGlowPen, roadTopR, roadBottomR);
            dc.DrawLine(_roadCorePen, roadTopR, roadBottomR);

            // 6d. 3D Unified Perspective Road System (100% Mathematically Continuous, Seamless Infinite Scroll)
            double Zmin = 70.0;
            double Zmax = 1400.0;
            double Zstep = 70.0;
            double roadSpeed = 360.0;
            double Zoffset = (_animationTime * roadSpeed) % Zstep;
            int numSegments = (int)Math.Ceiling((Zmax - Zmin) / Zstep) + 2;

            // Step 1: Terrain Horizontal Grid Lines & Shoulder Rumble Strips (Seamless 3D World Perspective)
            for (int i = 0; i <= numSegments; i++)
            {
                double Z = Zmin + i * Zstep - Zoffset;
                if (Z <= 25.0 || Z > Zmax) continue;

                double invZ = Zmin / Z;
                double y = horizon + floorH * invZ;
                if (y < horizon || y > h) continue;

                double fade = Math.Clamp((Zmax - Z) / (Zmax * 0.35), 0.0, 1.0);
                double roadHalfW = (roadTopW + (roadBottomW - roadTopW) * invZ) / 2.0;

                // Horizontal terrain grid lines (strictly outside road)
                byte gridAlpha = (byte)Math.Clamp(170 * fade * Math.Pow(invZ, 0.6), 10, 180);
                var pGrid = new Pen(new SolidColorBrush(Color.FromArgb(gridAlpha, 255, 0, 255)), 0.8 + invZ * 2.0);
                pGrid.Freeze();

                double rLeft = vpX - roadHalfW;
                double rRight = vpX + roadHalfW;
                if (rLeft > 0) dc.DrawLine(pGrid, new Point(0, y), new Point(rLeft - 2, y));
                if (rRight < w) dc.DrawLine(pGrid, new Point(rRight + 2, y), new Point(w, y));

                // Shoulder rumble strips
                double tickLen = 2.5 + invZ * 10.0;
                byte rAlpha = (byte)Math.Clamp(210 * fade * invZ, 15, 210);
                var tickPen = new Pen(new SolidColorBrush(Color.FromArgb(rAlpha, 255, 42, 133)), 1.0 + invZ * 2.0);
                tickPen.Freeze();
                dc.DrawLine(tickPen, new Point(rLeft - tickLen, y), new Point(rLeft, y));
                dc.DrawLine(tickPen, new Point(rRight, y), new Point(rRight + tickLen, y));
            }

            // Step 2: Animated Center Highway Dashes (100% Mathematically Continuous, Seamless Infinite Perspective Motion)
            double dashWorldLen = Zstep * 0.48; // Crisp 48% dash, 52% gap ratio
            for (int i = 0; i <= numSegments; i++)
            {
                double Znear = Zmin + i * Zstep - Zoffset;
                double Zfar = Znear + dashWorldLen;
                if (Znear <= 20.0 || Zfar > Zmax) continue;

                double yFar = horizon + floorH * (Zmin / Zfar);
                double yNear = horizon + floorH * (Zmin / Znear);

                // Smooth clipping at screen borders so dashes never pop in or out
                if (yNear < horizon || yFar > h) continue;
                yNear = Math.Min(yNear, h);
                yFar = Math.Max(yFar, horizon);

                double fade = Math.Clamp((Zmax - Zfar) / (Zmax * 0.35), 0.0, 1.0);
                double invZ = Zmin / Math.Max(Znear, Zmin);
                double dW = 1.2 + invZ * 3.2;
                byte dAlpha = (byte)Math.Clamp(240 * fade, 0, 240);

                if (dAlpha > 5 && yNear > yFar)
                {
                    var dashPen = new Pen(new SolidColorBrush(Color.FromArgb(dAlpha, 255, 225, 75)), dW);
                    dashPen.Freeze();
                    dc.DrawLine(dashPen, new Point(vpX, yFar), new Point(vpX, yNear));
                }
            }

            // 7. Clean Laser Horizon Line (Soft multi-stop fade, zero awkward smudge blobs)
            var horizonGlowPen = new Pen(new LinearGradientBrush(
                new GradientStopCollection
                {
                    new GradientStop(Color.FromArgb(0, 0, 240, 255), 0.0),
                    new GradientStop(Color.FromArgb(90, 255, 0, 200), 0.30),
                    new GradientStop(Color.FromArgb(240, 0, 255, 255), 0.50),
                    new GradientStop(Color.FromArgb(90, 255, 0, 200), 0.70),
                    new GradientStop(Color.FromArgb(0, 0, 240, 255), 1.0)
                },
                new Point(0, 0.5), new Point(1, 0.5)), 1.8);
            horizonGlowPen.Freeze();
            dc.DrawLine(horizonGlowPen, new Point(0, horizon), new Point(w, horizon));

            double carScale = Math.Clamp(w / 1200.0, 0.85, 1.25);

            // 8. Sometime Roadside Palm Trees Sweeping Past in 3D Perspective (The Heart of Vaporwave)
            UpdateAndDrawRoadsidePalmTrees(dc, vpX, horizon, floorH, w, h, carScale, roadTopW, roadBottomW, Zmin, Zmax, roadSpeed);

            // 9. Sometime Drive-By Traffic Car (Oncoming or Overtaking)
            UpdateAndDrawTrafficCar(dc, vpX, horizon, floorH, w, carScale, roadTopW, roadBottomW);

            // 10. Main Iconic 80s Synthwave Supercar (Random Lane Switching + Pretty Curvaceous Stance)
            DrawVaporwaveCar(dc, vpX, horizon, floorH, w, carScale, roadTopW, roadBottomW);

            if (_theme.FxOverlayEnabled)
            {
                DrawFloatingParticles(dc, w, horizon, Color.FromRgb(255, 42, 133), Color.FromRgb(0, 255, 255));
            }
        }

        private void SpawnPalmTree(double z, double side, double worldOffset, double heightVar = 0.0)
        {
            double worldX = side * Math.Abs(worldOffset);
            _palmTrees.Add(new RoadsidePalmTree
            {
                Z = z,
                Side = side,
                WorldX = worldX,
                ScaleVar = 0.88 + _rand.NextDouble() * 0.20,
                HeightVar = (heightVar != 0.0) ? heightVar : ((_rand.NextDouble() - 0.5) * 0.35),
                Lean = side * (0.28 + _rand.NextDouble() * 0.18), // Always lean outward away from the road
                Palette = (_rand.NextDouble() > 0.45) ? 0 : 1
            });
        }

        private void UpdateAndDrawRoadsidePalmTrees(DrawingContext dc, double vpX, double horizon, double floorH, double w, double h, double carScale, double roadTopW, double roadBottomW, double Zmin, double Zmax, double roadSpeed)
        {
            // 1. Initial sparse placement at scene startup (only 2 distant palms, one on each side)
            if (_palmTrees.Count == 0 && _animationTime < 1.0)
            {
                SpawnPalmTree(700.0, -1.0, 440.0);
                SpawnPalmTree(1150.0, 1.0, 560.0);
                _nextPalmTreeTime = _animationTime + 4.5;
            }

            // 2. Periodic dynamic spawning: strictly max 2-3 trees active at any time, 4.0 - 7.5s interval
            if (_palmTrees.Count < 3 && _animationTime >= _nextPalmTreeTime)
            {
                double side = (_rand.NextDouble() > 0.5) ? 1.0 : -1.0;
                double roll = _rand.NextDouble();

                if (roll < 0.65)
                {
                    // Vast Desert Palm (spawns across wide empty desert grid, filling outer landscape)
                    double worldOffset = 480.0 + _rand.NextDouble() * 320.0; // World X 480 to 800
                    SpawnPalmTree(Zmax + _rand.NextDouble() * 50.0, side, worldOffset, heightVar: 0.15);
                }
                else if (roll < 0.90)
                {
                    // Classic Roadside Palm (gliding past highway shoulder)
                    double worldOffset = 330.0 + _rand.NextDouble() * 110.0; // World X 330 to 440
                    SpawnPalmTree(Zmax + _rand.NextDouble() * 40.0, side, worldOffset, heightVar: 0.10);
                }
                else
                {
                    // Gateway Twin Palms (staggered left and right)
                    double worldOffset = 360.0 + _rand.NextDouble() * 120.0;
                    SpawnPalmTree(Zmax, -1.0, worldOffset, heightVar: 0.10);
                    SpawnPalmTree(Zmax + 45.0, 1.0, worldOffset + 50.0, heightVar: -0.10);
                }

                _nextPalmTreeTime = _animationTime + 4.0 + _rand.NextDouble() * 3.5;
            }

            // 3. Advance palm trees along highway in 3D world space
            double dt = 0.016;
            for (int i = _palmTrees.Count - 1; i >= 0; i--)
            {
                var tree = _palmTrees[i];
                tree.Z -= roadSpeed * dt;
                if (tree.Z < 55.0)
                {
                    _palmTrees.RemoveAt(i);
                }
            }

            if (_palmTrees.Count == 0) return;

            // 4. Sort back-to-front by Z for proper 3D perspective depth layering
            _palmTrees.Sort((a, b) => b.Z.CompareTo(a.Z));

            // 5. Render each roadside palm tree
            foreach (var tree in _palmTrees)
            {
                if (tree.Z <= 50.0 || tree.Z > Zmax + 120.0) continue;

                double invZ = Zmin / tree.Z;
                double baseY = horizon + floorH * invZ;
                if (baseY < horizon - 5.0 || baseY > h + 160.0) continue;

                // 100% True 3D Perspective Ray Projection:
                // Stationary ground object radiating outward from vanishing point.
                // As invZ increases (tree comes closer), baseX moves STRICTLY OUTWARD away from the middle!
                double baseX = vpX + tree.WorldX * invZ;

                // Guaranteed margin outside the road shoulder so trees never intrude onto road surface
                double roadHalfW = (roadTopW + (roadBottomW - roadTopW) * invZ) / 2.0;
                if (tree.Side < 0)
                {
                    baseX = Math.Min(baseX, (vpX - roadHalfW) - 18.0 * invZ);
                }
                else
                {
                    baseX = Math.Max(baseX, (vpX + roadHalfW) + 18.0 * invZ);
                }

                // Skip if completely off horizontal screen bounds
                if (baseX < -260.0 || baseX > w + 260.0) continue;

                // Majestic Vaporwave Sizing: Controlled scale curve ensures tall, elegant palms without ballooning
                double pScale = Math.Min(1.22, Math.Max(0.20, Math.Pow(invZ, 0.72))) * tree.ScaleVar * carScale;
                double trunkH = (290.0 + tree.HeightVar * 70.0) * pScale;
                double trunkW = (18.0 + tree.HeightVar * 5.0) * pScale;

                // Atmospheric fade near distant horizon (smooth seamless emergence)
                double fade = Math.Clamp((Zmax - tree.Z) / (Zmax * 0.25), 0.0, 1.0);
                if (fade < 0.02) continue;

                bool pushed = false;
                if (fade < 0.98)
                {
                    dc.PushOpacity(fade);
                    pushed = true;
                }

                // Select neon color palette
                Pen edgePen = (tree.Palette == 0) ? _palmPinkPen : _palmCyanPen;
                Pen glowPen = (tree.Palette == 0) ? _palmPinkGlowPen : _palmCyanGlowPen;

                // Crown apex coordinates (with natural leaning outward curve)
                double crownX = baseX + (tree.Side * 35.0 + tree.Lean * 42.0) * pScale;
                double crownY = baseY - trunkH;

                // A. Base shadow on terrain
                dc.DrawEllipse(_palmTrunkBrush, null, new Point(baseX, baseY), trunkW * 1.8, trunkW * 0.6);

                // B. Curved Slender Trunk
                double ctrlX = baseX + (tree.Side * 18.0 + tree.Lean * 22.0) * pScale;
                double ctrlY = baseY - trunkH * 0.48;

                var trunkGeo = new StreamGeometry();
                using (var ctx = trunkGeo.Open())
                {
                    ctx.BeginFigure(new Point(baseX - trunkW * 0.5, baseY), true, true);
                    ctx.QuadraticBezierTo(
                        new Point(ctrlX - trunkW * 0.32, ctrlY),
                        new Point(crownX - trunkW * 0.20, crownY), true, false);
                    ctx.LineTo(new Point(crownX + trunkW * 0.20, crownY), true, false);
                    ctx.QuadraticBezierTo(
                        new Point(ctrlX + trunkW * 0.32, ctrlY),
                        new Point(baseX + trunkW * 0.5, baseY), true, false);
                }
                trunkGeo.Freeze();
                dc.DrawGeometry(_palmTrunkBrush, edgePen, trunkGeo);

                // Stylized trunk bark segment notches
                int notches = 5;
                for (int n = 1; n <= notches; n++)
                {
                    double nt = n / (double)(notches + 1);
                    double nx = baseX + (crownX - baseX) * nt;
                    double ny = baseY + (crownY - baseY) * nt;
                    double nw = trunkW * (0.5 + (1.0 - nt) * 0.45);
                    dc.DrawLine(edgePen, new Point(nx - nw * 0.5, ny), new Point(nx + nw * 0.5, ny));
                }

                // C. Crown Center Coconuts Accent (Tri-cluster)
                double nutR = 5.0 * pScale;
                dc.DrawEllipse(_palmTrunkBrush, edgePen, new Point(crownX - 5.0 * pScale, crownY + 3.5 * pScale), nutR, nutR);
                dc.DrawEllipse(_palmTrunkBrush, edgePen, new Point(crownX + 5.0 * pScale, crownY + 3.5 * pScale), nutR, nutR);
                dc.DrawEllipse(_palmTrunkBrush, edgePen, new Point(crownX, crownY + 6.0 * pScale), nutR, nutR);

                // D. Iconic Sweeping Tropical Palm Fronds (8 Lush Backlit Leaves with Wide Canopy)
                double sway = Math.Sin(_animationTime * 3.6 + tree.Z * 0.02) * 3.8 * pScale;

                // Draw frond ambient glow halo
                foreach (var cfg in _palmFrondConfigs)
                {
                    double rad = (cfg.Angle + sway * 1.5) * (Math.PI / 180.0);
                    double tipX = crownX + Math.Cos(rad) * cfg.Len * pScale;
                    double tipY = crownY + Math.Sin(rad) * cfg.Len * pScale + cfg.Droop * pScale;
                    dc.DrawLine(glowPen, new Point(crownX, crownY), new Point(tipX, tipY));
                }

                // Draw frond leaf geometry with backlit silhouette and neon rim
                foreach (var cfg in _palmFrondConfigs)
                {
                    double rad = (cfg.Angle + sway * 1.5) * (Math.PI / 180.0);
                    double tipX = crownX + Math.Cos(rad) * cfg.Len * pScale;
                    double tipY = crownY + Math.Sin(rad) * cfg.Len * pScale + cfg.Droop * pScale;

                    double stemDx = tipX - crownX;
                    double stemDy = tipY - crownY;
                    double stemLen = Math.Sqrt(stemDx * stemDx + stemDy * stemDy);
                    if (stemLen < 0.1) continue;

                    double nx = -stemDy / stemLen;
                    double ny = stemDx / stemLen;
                    double midX = crownX + stemDx * 0.5;
                    double midY = crownY + stemDy * 0.5;
                    double bulge = cfg.Bulge * pScale;

                    var frondGeo = new StreamGeometry();
                    using (var ctx = frondGeo.Open())
                    {
                        ctx.BeginFigure(new Point(crownX, crownY), true, true);
                        ctx.QuadraticBezierTo(
                            new Point(midX + nx * bulge * 0.6, midY + ny * bulge * 0.6),
                            new Point(tipX, tipY), true, false);
                        ctx.QuadraticBezierTo(
                            new Point(midX - nx * bulge * 0.6, midY - ny * bulge * 0.6),
                            new Point(crownX, crownY), true, false);
                    }
                    frondGeo.Freeze();
                    dc.DrawGeometry(_palmFrondBrush, edgePen, frondGeo);
                }

                if (pushed)
                {
                    dc.Pop();
                }
            }
        }

        private void UpdateAndDrawTrafficCar(DrawingContext dc, double vpX, double horizon, double floorH, double w, double carScale, double roadTopW, double roadBottomW)
        {
            if (_trafficProgress < 0)
            {
                if (_animationTime >= _nextTrafficTime)
                {
                    _trafficProgress = 0.0;
                    _trafficType = (_rand.NextDouble() > 0.45) ? 0 : 1;
                    // Drive in the lane opposite to the main car's current target lane so cars pass cleanly!
                    _trafficLane = (_mainCarTargetLane >= 0) ? -1.0 : 1.0;
                    _nextTrafficTime = _animationTime + 7.0 + _rand.NextDouble() * 6.5; // Every 7 - 13.5s
                }
                return;
            }

            // Advance traffic car
            _trafficProgress += 0.016 * 0.42; // ~2.4 seconds pass time
            if (_trafficProgress >= 1.0)
            {
                _trafficProgress = -1.0;
                return;
            }

            double p = _trafficProgress;

            if (_trafficType == 0)
            {
                // ==================== TYPE 0: ONCOMING SPORTS CAR (Approaching from distant horizon) ====================
                double tPersp = Math.Pow(p, 2.2);
                double tY = horizon + floorH * tPersp;
                double tScale = 0.16 + tPersp * 0.90;
                double curRoadW = roadTopW + (roadBottomW - roadTopW) * tPersp;
                double tX = vpX + _trafficLane * (curRoadW * 0.25);

                double tw = 46.0 * tScale * carScale;
                double th = 20.0 * tScale * carScale;

                // 1. Headlight beam cones lighting the road ahead
                double beamLen = 25.0 + tPersp * 60.0;
                var beamBrush = new LinearGradientBrush(
                    Color.FromArgb((byte)Math.Clamp(tPersp * 110, 15, 110), 255, 255, 220),
                    Color.FromArgb(0, 255, 255, 220),
                    new Point(0.5, 0), new Point(0.5, 1));
                dc.DrawEllipse(beamBrush, null, new Point(tX, tY + th * 0.8 + beamLen * 0.4), tw * 0.65, beamLen * 0.5);

                // 2. Front bumper and hood
                var frontGeo = new StreamGeometry();
                using (var ctx = frontGeo.Open())
                {
                    ctx.BeginFigure(new Point(tX - tw * 0.44, tY + th * 0.72), true, true);
                    ctx.LineTo(new Point(tX + tw * 0.44, tY + th * 0.72), true, false);
                    ctx.LineTo(new Point(tX + tw * 0.36, tY + th * 0.30), true, false);
                    ctx.LineTo(new Point(tX - tw * 0.36, tY + th * 0.30), true, false);
                }
                frontGeo.Freeze();
                dc.DrawGeometry(_trafficCyanBodyBrush, _trafficCyanEdgePen, frontGeo);

                // 3. Windshield
                var windGeo = new StreamGeometry();
                using (var ctx = windGeo.Open())
                {
                    ctx.BeginFigure(new Point(tX - tw * 0.30, tY + th * 0.30), true, true);
                    ctx.LineTo(new Point(tX + tw * 0.30, tY + th * 0.30), true, false);
                    ctx.LineTo(new Point(tX + tw * 0.20, tY + th * 0.10), true, false);
                    ctx.LineTo(new Point(tX - tw * 0.20, tY + th * 0.10), true, false);
                }
                windGeo.Freeze();
                dc.DrawGeometry(_carWindowBrush, _trafficCyanEdgePen, windGeo);

                // 4. Twin Glowing Headlights (Incandescent Gold)
                double hlL = tX - tw * 0.32;
                double hlR = tX + tw * 0.32;
                double hlY = tY + th * 0.52;
                double hlRSize = 2.5 + tPersp * 5.0;
                dc.DrawEllipse(_trafficHeadlightBrush, null, new Point(hlL, hlY), hlRSize, hlRSize * 0.7);
                dc.DrawEllipse(_trafficHeadlightBrush, null, new Point(hlR, hlY), hlRSize, hlRSize * 0.7);
            }
            else
            {
                // ==================== TYPE 1: OVERTAKING RIVAL CAR (Speeding forward into sunset) ====================
                double tPersp = 1.0 - Math.Pow(p, 1.7); // 1.0 -> 0.0
                double tY = horizon + floorH * (0.16 + 0.65 * tPersp);
                double tScale = 0.20 + tPersp * 0.88;
                double curRoadW = roadTopW + (roadBottomW - roadTopW) * (0.16 + 0.65 * tPersp);
                double tX = vpX + _trafficLane * (curRoadW * 0.25);

                double tw = 46.0 * tScale * carScale;
                double th = 20.0 * tScale * carScale;

                // 1. Neon Underglow
                dc.DrawEllipse(_carUnderglowBrush, null, new Point(tX, tY + th * 0.88), tw * 0.55, th * 0.22);

                // 2. Rear Body
                var rivalGeo = new StreamGeometry();
                using (var ctx = rivalGeo.Open())
                {
                    ctx.BeginFigure(new Point(tX - tw * 0.44, tY + th * 0.74), true, true);
                    ctx.LineTo(new Point(tX + tw * 0.44, tY + th * 0.74), true, false);
                    ctx.LineTo(new Point(tX + tw * 0.38, tY + th * 0.38), true, false);
                    ctx.LineTo(new Point(tX - tw * 0.38, tY + th * 0.38), true, false);
                }
                rivalGeo.Freeze();
                dc.DrawGeometry(_trafficCyanBodyBrush, _trafficCyanEdgePen, rivalGeo);

                // 3. Cabin
                var cabGeo = new StreamGeometry();
                using (var ctx = cabGeo.Open())
                {
                    ctx.BeginFigure(new Point(tX - tw * 0.32, tY + th * 0.38), true, true);
                    ctx.LineTo(new Point(tX + tw * 0.32, tY + th * 0.38), true, false);
                    ctx.LineTo(new Point(tX + tw * 0.22, tY + th * 0.14), true, false);
                    ctx.LineTo(new Point(tX - tw * 0.22, tY + th * 0.14), true, false);
                }
                cabGeo.Freeze();
                dc.DrawGeometry(_carWindowBrush, _trafficCyanEdgePen, cabGeo);

                // 4. Cyan Taillight Bar
                var tPen = new Pen(new SolidColorBrush(Color.FromArgb(240, 0, 255, 255)), 1.8 * tScale);
                tPen.Freeze();
                dc.DrawLine(tPen, new Point(tX - tw * 0.34, tY + th * 0.52), new Point(tX + tw * 0.34, tY + th * 0.52));

                // 5. Twin Exhaust Flames
                double flameR = (1.5 + Math.Sin(_animationTime * 30.0) * 0.8) * tScale;
                dc.DrawEllipse(_carFlameBrush, null, new Point(tX - tw * 0.16, tY + th * 0.80), flameR, flameR * 0.7);
                dc.DrawEllipse(_carFlameBrush, null, new Point(tX + tw * 0.16, tY + th * 0.80), flameR, flameR * 0.7);
            }
        }

        private void DrawVaporwaveCar(DrawingContext dc, double vpX, double horizon, double floorH, double w, double carScale, double roadTopW, double roadBottomW)
        {
            // Sleek, perfectly proportioned supercar: 50px wide × 22px high (fits inside ~100px lane with 25px breathing room on both sides!)
            double carBaseY = horizon + floorH * 0.46;
            double carW = 50.0 * carScale;
            double carH = 22.0 * carScale;

            // Engine / suspension idle bounce
            double bounce = Math.Sin(_animationTime * 14.0) * 0.55;
            // Highway cruising subtle steering drift
            double drift = Math.Sin(_animationTime * 0.70) * 2.0;

            // ==================== DYNAMIC RANDOM LANE SWITCHING ====================
            if (_animationTime >= _nextLaneSwitchTime)
            {
                _mainCarTargetLane = (_mainCarTargetLane <= 0) ? 1.0 : -1.0;
                _laneChangeStart = _mainCarCurrentLane;
                _laneChangeProgress = 0.0;
                _nextLaneSwitchTime = _animationTime + 5.0 + _rand.NextDouble() * 5.0; // Switch every 5 - 10 seconds
            }

            if (_laneChangeProgress < 1.0)
            {
                _laneChangeProgress += 0.016 * 0.85; // Smooth 1.2 second lane transition
                double tProg = Math.Clamp(_laneChangeProgress, 0.0, 1.0);
                double ease = (1.0 - Math.Cos(tProg * Math.PI)) * 0.5; // Cosine S-curve easing
                _mainCarCurrentLane = _laneChangeStart + (_mainCarTargetLane - _laneChangeStart) * ease;
            }

            // Calculate lane lateral offset based on road width at the car's perspective height
            double tCar = (carBaseY - horizon) / floorH;
            double roadWidthAtCar = roadTopW + (roadBottomW - roadTopW) * tCar;
            double laneOffset = roadWidthAtCar * 0.25;

            double carX = vpX + (_mainCarCurrentLane * laneOffset) + drift;
            double carY = carBaseY + bounce;

            // Steering roll/tilt during lane change
            double steerDirection = _mainCarTargetLane - _laneChangeStart;
            double steerTilt = (_laneChangeProgress < 1.0) ? (steerDirection * Math.Sin(_laneChangeProgress * Math.PI) * 2.0) : 0;

            // 1. Neon Ground-Effect Underglow on Asphalt
            dc.DrawEllipse(_carUnderglowBrush, null, new Point(carX, carY + carH * 0.86), carW * 0.65, carH * 0.30);

            // 2. Wide Low-Profile Racing Slicks (Negative Camber & Alloy Accent)
            double tireW = carW * 0.14;
            double tireH = carH * 0.46;
            var leftTireRect = new Rect(carX - carW * 0.47, carY + carH * 0.48, tireW, tireH);
            var rightTireRect = new Rect(carX + carW * 0.33, carY + carH * 0.48, tireW, tireH);
            dc.DrawRoundedRectangle(_carTireBrush, null, leftTireRect, 2.0, 2.0);
            dc.DrawRoundedRectangle(_carTireBrush, null, rightTireRect, 2.0, 2.0);

            // 3. Lower Aerodynamic Diffuser with Vertical Strakes & Bottom Trim
            var diffuserGeo = new StreamGeometry();
            using (var ctx = diffuserGeo.Open())
            {
                ctx.BeginFigure(new Point(carX - carW * 0.30, carY + carH * 0.68), true, true);
                ctx.LineTo(new Point(carX + carW * 0.30, carY + carH * 0.68), true, false);
                ctx.LineTo(new Point(carX + carW * 0.26, carY + carH * 0.90), true, false);
                ctx.LineTo(new Point(carX - carW * 0.26, carY + carH * 0.90), true, false);
            }
            diffuserGeo.Freeze();
            dc.DrawGeometry(_carTireBrush, null, diffuserGeo);

            // Vertical diffuser strakes
            dc.DrawLine(_diffuserFinPen, new Point(carX - carW * 0.10, carY + carH * 0.70), new Point(carX - carW * 0.09, carY + carH * 0.90));
            dc.DrawLine(_diffuserFinPen, new Point(carX, carY + carH * 0.70), new Point(carX, carY + carH * 0.90));
            dc.DrawLine(_diffuserFinPen, new Point(carX + carW * 0.10, carY + carH * 0.70), new Point(carX + carW * 0.09, carY + carH * 0.90));

            // Bottom neon cyan trim line along diffuser
            dc.DrawLine(_carCyanEdgePen, new Point(carX - carW * 0.26, carY + carH * 0.90), new Point(carX + carW * 0.26, carY + carH * 0.90));

            // 4. Quad Polished Chrome Exhaust Tips with Dynamic Afterburner Flame Points
            double exL1 = carX - carW * 0.22;
            double exL2 = carX - carW * 0.15;
            double exR1 = carX + carW * 0.15;
            double exR2 = carX + carW * 0.22;
            double exY = carY + carH * 0.79;

            dc.DrawEllipse(_carTireBrush, _carExhaustPen, new Point(exL1, exY), 2.2, 1.8);
            dc.DrawEllipse(_carTireBrush, _carExhaustPen, new Point(exL2, exY), 2.2, 1.8);
            dc.DrawEllipse(_carTireBrush, _carExhaustPen, new Point(exR1, exY), 2.2, 1.8);
            dc.DrawEllipse(_carTireBrush, _carExhaustPen, new Point(exR2, exY), 2.2, 1.8);

            double flameR = (1.2 + Math.Sin(_animationTime * 32.0) * 0.5) * carScale;
            dc.DrawEllipse(_carFlameBrush, null, new Point(exL1, exY), flameR, flameR * 0.6);
            dc.DrawEllipse(_carFlameBrush, null, new Point(exL2, exY), flameR, flameR * 0.6);
            dc.DrawEllipse(_carFlameBrush, null, new Point(exR1, exY), flameR, flameR * 0.6);
            dc.DrawEllipse(_carFlameBrush, null, new Point(exR2, exY), flameR, flameR * 0.6);

            // 5. Muscular Sculpted Rear Fenders & Bodywork (Curvaceous Supercar Haunches)
            var bodyGeo = new StreamGeometry();
            using (var ctx = bodyGeo.Open())
            {
                ctx.BeginFigure(new Point(carX - carW * 0.30, carY + carH * 0.82), true, true);
                ctx.LineTo(new Point(carX - carW * 0.47, carY + carH * 0.76), true, false);
                // Muscular flared left hip
                ctx.QuadraticBezierTo(
                    new Point(carX - carW * 0.49, carY + carH * 0.48),
                    new Point(carX - carW * 0.38 + steerTilt, carY + carH * 0.36), true, false);
                // Rear decklid
                ctx.LineTo(new Point(carX + carW * 0.38 + steerTilt, carY + carH * 0.36), true, false);
                // Muscular flared right hip
                ctx.QuadraticBezierTo(
                    new Point(carX + carW * 0.49, carY + carH * 0.48),
                    new Point(carX + carW * 0.47, carY + carH * 0.76), true, false);
                ctx.LineTo(new Point(carX + carW * 0.30, carY + carH * 0.82), true, false);
            }
            bodyGeo.Freeze();
            dc.DrawGeometry(_carBodyBrush, _carPinkEdgePen, bodyGeo);

            // 6. Sleek Aerodynamic Fastback Cabin & Smoked Sunset Glass
            var cabinGeo = new StreamGeometry();
            using (var ctx = cabinGeo.Open())
            {
                ctx.BeginFigure(new Point(carX - carW * 0.30 + steerTilt, carY + carH * 0.36), true, true);
                ctx.QuadraticBezierTo(
                    new Point(carX - carW * 0.26 + steerTilt, carY + carH * 0.20),
                    new Point(carX - carW * 0.18 + steerTilt * 1.2, carY + carH * 0.10), true, false);
                ctx.LineTo(new Point(carX + carW * 0.18 + steerTilt * 1.2, carY + carH * 0.10), true, false);
                ctx.QuadraticBezierTo(
                    new Point(carX + carW * 0.26 + steerTilt, carY + carH * 0.20),
                    new Point(carX + carW * 0.30 + steerTilt, carY + carH * 0.36), true, false);
            }
            cabinGeo.Freeze();
            dc.DrawGeometry(_carWindowBrush, _carPinkEdgePen, cabinGeo);

            // 3 Crisp Louver Slats across the fastback glass
            double[] louverYs = { carY + carH * 0.16, carY + carH * 0.22, carY + carH * 0.28 };
            double[] louverWs = { carW * 0.40, carW * 0.46, carW * 0.52 };
            for (int i = 0; i < louverYs.Length; i++)
            {
                double ly = louverYs[i];
                double lw = louverWs[i];
                double lx = carX + steerTilt * 0.7;
                dc.DrawLine(_carLouverPen, new Point(lx - lw / 2, ly), new Point(lx + lw / 2, ly));
            }

            // 7. Iconic Cyberpunk Taillight System (Recessed Housing + Segmented End Clusters + Continuous Neon Beam)
            var tailBgRect = new Rect(carX - carW * 0.37 + steerTilt * 0.5, carY + carH * 0.43, carW * 0.74, carH * 0.18);
            dc.DrawRoundedRectangle(_carTireBrush, null, tailBgRect, 2.0, 2.0);

            // Segmented left and right geometric taillight blocks
            var leftCluster = new Rect(carX - carW * 0.35 + steerTilt * 0.5, carY + carH * 0.46, carW * 0.08, carH * 0.12);
            var rightCluster = new Rect(carX + carW * 0.27 + steerTilt * 0.5, carY + carH * 0.46, carW * 0.08, carH * 0.12);
            dc.DrawRoundedRectangle(_carBrakeClusterBrush, null, leftCluster, 1.0, 1.0);
            dc.DrawRoundedRectangle(_carBrakeClusterBrush, null, rightCluster, 1.0, 1.0);

            // Multi-tier continuous laser taillight bar
            Point tailStart = new Point(carX - carW * 0.35 + steerTilt * 0.5, carY + carH * 0.52);
            Point tailEnd = new Point(carX + carW * 0.35 + steerTilt * 0.5, carY + carH * 0.52);
            dc.DrawLine(_carTailGlowPen, tailStart, tailEnd);
            dc.DrawLine(_carTailMidPen, tailStart, tailEnd);
            dc.DrawLine(_carTailCorePen, tailStart, tailEnd);

            // Flashing amber LED turn blinker during lane changes
            if (_laneChangeProgress < 1.0 && Math.Sin(_animationTime * 18.0) > 0)
            {
                double blinkerX = (steerDirection > 0) ? (carX + carW * 0.34 + steerTilt * 0.5) : (carX - carW * 0.34 + steerTilt * 0.5);
                dc.DrawEllipse(_blinkerBrush, null, new Point(blinkerX, carY + carH * 0.52), 2.2, 2.2);
            }

            // 8. Sculpted Aerodynamic GT Rear Wing / Spoiler
            double wingTilt = steerTilt * 1.3;
            // Swan-neck aerodynamic wing pylons
            dc.DrawLine(_carWingPylonPen, new Point(carX - carW * 0.18 + steerTilt * 0.6, carY + carH * 0.36), new Point(carX - carW * 0.17 + wingTilt, carY + carH * 0.16));
            dc.DrawLine(_carWingPylonPen, new Point(carX + carW * 0.18 + steerTilt * 0.6, carY + carH * 0.36), new Point(carX + carW * 0.17 + wingTilt, carY + carH * 0.16));

            // Contoured aerodynamic wing airfoil with winglets
            var wingGeo = new StreamGeometry();
            using (var ctx = wingGeo.Open())
            {
                ctx.BeginFigure(new Point(carX - carW * 0.40 + wingTilt, carY + carH * 0.14), true, true);
                ctx.LineTo(new Point(carX + carW * 0.40 + wingTilt, carY + carH * 0.14), true, false);
                ctx.LineTo(new Point(carX + carW * 0.38 + wingTilt, carY + carH * 0.20), true, false);
                ctx.LineTo(new Point(carX - carW * 0.38 + wingTilt, carY + carH * 0.20), true, false);
            }
            wingGeo.Freeze();
            dc.DrawGeometry(_carBodyBrush, _carCyanEdgePen, wingGeo);

            // Vertical aerodynamic winglets at wingtips
            dc.DrawLine(_carPinkEdgePen, new Point(carX - carW * 0.40 + wingTilt, carY + carH * 0.11), new Point(carX - carW * 0.40 + wingTilt, carY + carH * 0.22));
            dc.DrawLine(_carPinkEdgePen, new Point(carX + carW * 0.40 + wingTilt, carY + carH * 0.11), new Point(carX + carW * 0.40 + wingTilt, carY + carH * 0.22));

            // High-mount 3rd brake light centered under wing
            dc.DrawLine(_carTailMidPen, new Point(carX - carW * 0.08 + wingTilt, carY + carH * 0.23), new Point(carX + carW * 0.08 + wingTilt, carY + carH * 0.23));
        }

        private void DrawEnhancedRetroSun(DrawingContext dc, double sunCx, double sunCy, double sunRadius, double horizon)
        {
            // 1. Rotating Celestial Corona Flare Rays (Solar god-rays radiating behind disk)
            int rayBeams = 14;
            double rayAngleOffset = _animationTime * 0.08;
            for (int i = 0; i < rayBeams; i++)
            {
                double a1 = (Math.PI * 2 / rayBeams) * i + rayAngleOffset;
                double a2 = a1 + (Math.PI * 2 / rayBeams) * 0.42;

                double rOuter = sunRadius * (2.2 + 0.15 * Math.Sin(_animationTime * 1.5 + i));

                var rayGeo = new StreamGeometry();
                using (var ctx = rayGeo.Open())
                {
                    ctx.BeginFigure(new Point(sunCx, sunCy), true, true);
                    ctx.LineTo(new Point(sunCx + Math.Cos(a1) * rOuter, sunCy + Math.Sin(a1) * rOuter), true, false);
                    ctx.LineTo(new Point(sunCx + Math.Cos(a2) * rOuter, sunCy + Math.Sin(a2) * rOuter), true, false);
                }
                rayGeo.Freeze();

                var rayBrush = new RadialGradientBrush(
                    Color.FromArgb(24, 255, 60, 160),
                    Color.FromArgb(0, 255, 60, 160))
                {
                    Center = new Point(sunCx, sunCy),
                    GradientOrigin = new Point(sunCx, sunCy),
                    RadiusX = rOuter,
                    RadiusY = rOuter,
                    MappingMode = BrushMappingMode.Absolute
                };
                dc.DrawGeometry(rayBrush, null, rayGeo);
            }

            // 2. Multi-tier Pulsing Ambient Corona Bloom
            double pulse = 1.0 + 0.045 * Math.Sin(_animationTime * 2.2);

            // Wide soft atmospheric haze
            var outerHaze = new RadialGradientBrush(
                Color.FromArgb(70, 255, 42, 133),
                Color.FromArgb(0, 255, 42, 133))
            {
                Center = new Point(sunCx, sunCy),
                GradientOrigin = new Point(sunCx, sunCy),
                RadiusX = sunRadius * 2.4 * pulse,
                RadiusY = sunRadius * 2.4 * pulse,
                MappingMode = BrushMappingMode.Absolute
            };
            dc.DrawEllipse(outerHaze, null, new Point(sunCx, sunCy), sunRadius * 2.4 * pulse, sunRadius * 2.4 * pulse);

            // Intense inner heat halo rings
            for (int r = 8; r > 0; r -= 2)
            {
                byte glowAlpha = (byte)(35 * (r / 8.0));
                var glowPen = new Pen(new SolidColorBrush(Color.FromArgb(glowAlpha, 255, 140, 50)), r * 3.8 * pulse);
                dc.DrawEllipse(null, glowPen, new Point(sunCx, sunCy), sunRadius + r * 2.2, sunRadius + r * 2.2);
            }

            // 3. 4-Stop Blazing Furnace Solar Body
            var sunBodyBrush = new LinearGradientBrush(
                new GradientStopCollection
                {
                    new GradientStop(Color.FromRgb(216, 0, 100), 0.0),    // Deep cosmic magenta
                    new GradientStop(Color.FromRgb(255, 0, 128), 0.32),   // Neon hot pink
                    new GradientStop(Color.FromRgb(255, 106, 0), 0.68),   // Blazing sunset orange
                    new GradientStop(Color.FromRgb(255, 240, 90), 1.0)    // Incandescent gold
                },
                new Point(0.5, 0), new Point(0.5, 1));
            dc.DrawEllipse(sunBodyBrush, null, new Point(sunCx, sunCy), sunRadius, sunRadius);

            // 4. Perspective Horizontal Scanline Cuts with Glowing Edges
            double stripeBaseGap = Math.Max(7, sunRadius / 9);
            double startY = sunCy - sunRadius * 0.15;
            double totalSpan = (sunCy + sunRadius) - startY;

            // Clip all horizontal cuts strictly to the circle of the sun so NO corners or edges stick out!
            var sunClip = new EllipseGeometry(new Point(sunCx, sunCy), sunRadius, sunRadius);
            sunClip.Freeze();
            dc.PushClip(sunClip);

            try
            {
                for (double sy = startY; sy < sunCy + sunRadius; sy += stripeBaseGap * 1.7)
                {
                    double dy = sy - sunCy;
                    double halfChord = Math.Sqrt(Math.Max(0, sunRadius * sunRadius - dy * dy));
                    if (halfChord > 0)
                    {
                        double tNorm = Math.Clamp((sy - startY) / totalSpan, 0.0, 1.0);
                        double cutHeight = Math.Max(2.5, Math.Pow(tNorm, 1.6) * (stripeBaseGap * 0.85));

                        // Draw cut rectangle spanning beyond chord - PushClip guarantees 100% circular boundary with zero black corners
                        var cutRect = new Rect(sunCx - halfChord - 2, sy, (halfChord + 2) * 2, cutHeight);
                        dc.DrawRectangle(_slitCutBrush, null, cutRect);

                        // Searing hot top edge glow on each cut
                        dc.DrawLine(_slitHeatEdgePen, new Point(sunCx - halfChord - 1, sy), new Point(sunCx + halfChord + 1, sy));
                    }
                }
            }
            finally
            {
                dc.Pop();
            }

            // 5. Crisp Neon Rim
            dc.DrawEllipse(null, _sunRimPen, new Point(sunCx, sunCy), sunRadius, sunRadius);
        }

        private void DrawVaporwaveMountains(DrawingContext dc, double w, double horizon)
        {
            var geo = new StreamGeometry();
            using (var ctx = geo.Open())
            {
                ctx.BeginFigure(new Point(0, horizon), true, true);
                double[] peakRatios = { 0.08, 0.22, 0.38, 0.54, 0.68, 0.85, 0.96 };
                double[] peakHeights = { 35, 75, 45, 90, 60, 80, 40 };

                double prevX = 0;
                for (int i = 0; i < peakRatios.Length; i++)
                {
                    double px = w * peakRatios[i];
                    double py = horizon - peakHeights[i];
                    double midX = (prevX + px) / 2;
                    ctx.LineTo(new Point(midX, horizon - 15), true, false);
                    ctx.LineTo(new Point(px, py), true, false);
                    prevX = px;
                }
                ctx.LineTo(new Point(w, horizon), true, false);
            }
            geo.Freeze();

            var mtnBrush = new SolidColorBrush(Color.FromRgb(18, 4, 32));
            var mtnPen = new Pen(new SolidColorBrush(Color.FromArgb(180, 255, 0, 180)), 1.5);
            dc.DrawGeometry(mtnBrush, mtnPen, geo);
        }

        private void DrawSoundWave(DrawingContext dc, double w, double h)
        {
            // Dark professional audio laboratory base
            dc.DrawRectangle(_soundWaveBgBrush, null, new Rect(0, 0, w, h));

            // Retrieve real-time desktop loopback audio data from WASAPI
            Span<float> bands = _soundWaveBands;
            Span<float> waveform = _soundWaveWaveform;
            TheOneTranslator.Services.AudioVisualizerService.Instance.UpdateAndGetVisualization(
                bands,
                waveform,
                out float smoothPeak,
                out float audioActivity,
                out float bass,
                out float mid);

            // Oscilloscope fine calibration grid (Combined into 1 geometry for instant GPU draw)
            var gridGeo = new StreamGeometry();
            using (var ctx = gridGeo.Open())
            {
                for (double x = 0; x < w; x += 40)
                {
                    ctx.BeginFigure(new Point(x, 0), false, false);
                    ctx.LineTo(new Point(x, h), true, false);
                }
                for (double y = 0; y < h; y += 30)
                {
                    ctx.BeginFigure(new Point(0, y), false, false);
                    ctx.LineTo(new Point(w, y), true, false);
                }
            }
            gridGeo.Freeze();
            dc.DrawGeometry(null, _soundWaveGridPen, gridGeo);

            // Center oscilloscope crosshair with calibration ticks (Combined into 1 geometry)
            var crossGeo = new StreamGeometry();
            using (var ctx = crossGeo.Open())
            {
                ctx.BeginFigure(new Point(w / 2, 0), false, false);
                ctx.LineTo(new Point(w / 2, h), true, false);
                ctx.BeginFigure(new Point(0, h / 2), false, false);
                ctx.LineTo(new Point(w, h / 2), true, false);

                for (double y = h / 2 - 150; y <= h / 2 + 150; y += 15)
                {
                    ctx.BeginFigure(new Point(w / 2 - 4, y), false, false);
                    ctx.LineTo(new Point(w / 2 + 4, y), true, false);
                }
                for (double x = w / 2 - 200; x <= w / 2 + 200; x += 20)
                {
                    ctx.BeginFigure(new Point(x, h / 2 - 4), false, false);
                    ctx.LineTo(new Point(x, h / 2 + 4), true, false);
                }
            }
            crossGeo.Freeze();
            dc.DrawGeometry(null, _soundWaveCrossPen, crossGeo);

            // Live Audio Studio Status HUD readout in top-right
            string statusText = audioActivity > 0.05f
                ? $"LIVE AUDIO (WASAPI) • PEAK {(int)(smoothPeak * 100)}% • BASS {(int)(bass * 100)}%"
                : "DESKTOP AUDIO: MONITORING (READY FOR PLAYBACK)";
            var formattedText = new FormattedText(
                statusText,
                System.Globalization.CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                _soundWaveTypeface,
                10.0,
                _soundWaveTextBrush,
                VisualTreeHelper.GetDpi(this).PixelsPerDip);
            dc.DrawText(formattedText, new Point(w - formattedText.Width - 24, 18));

            double cy = h / 2;

            // Concentric audio pulse ripples expanding from center, pulsating to live beats
            double pulseSpeed = 60.0 + (smoothPeak * 160.0 * audioActivity);
            double rPulse = ((_animationTime * pulseSpeed) % (w * 0.45));
            byte maxAlpha = (byte)(35 + (smoothPeak * 185.0 * audioActivity));
            byte aPulse = (byte)Math.Clamp((1.0 - rPulse / (w * 0.45)) * maxAlpha, 0, 220);
            if (aPulse > 0)
            {
                Color rippleCol = Color.FromArgb(aPulse,
                    (byte)Math.Clamp(smoothPeak * 220, 0, 255),
                    (byte)Math.Clamp(240 - smoothPeak * 50, 140, 240),
                    255);
                var pulsePen = new Pen(new SolidColorBrush(rippleCol), 1.5 + (smoothPeak * 3.0 * audioActivity));
                pulsePen.Freeze();
                dc.DrawEllipse(null, pulsePen, new Point(w / 2, cy), rPulse, rPulse * 0.65);
            }

            // Dynamic Equalizer / Spectrum Frequency Bars along bottom (Combined into 1 batch geometry)
            int bars = TheOneTranslator.Services.AudioVisualizerService.BandCount;
            double barW = (w - 40) / bars;
            var barGeo = new StreamGeometry();
            using (var ctx = barGeo.Open())
            {
                for (int i = 0; i < bars; i++)
                {
                    double bx = 20 + i * barW;
                    float realBand = i < bands.Length ? bands[i] : 0f;
                    double idleFreq = (Math.Abs(Math.Sin(i * 0.32 + _animationTime * 1.6)) * 0.55
                                    + Math.Abs(Math.Cos(i * 0.68 - _animationTime * 1.1)) * 0.45) * 0.16;
                    double combinedFreq = (realBand * audioActivity) + (idleFreq * (1.0 - audioActivity));
                    double barH = 6 + combinedFreq * (h * 0.30);
                    double by = h - 20 - barH;

                    ctx.BeginFigure(new Point(bx + 1.5, by), true, true);
                    ctx.LineTo(new Point(bx + barW - 1.5, by), true, false);
                    ctx.LineTo(new Point(bx + barW - 1.5, by + barH), true, false);
                    ctx.LineTo(new Point(bx + 1.5, by + barH), true, false);
                }
            }
            barGeo.Freeze();
            dc.DrawGeometry(_soundWaveBarBrush, null, barGeo);

            double step = 4.0;

            // ==================== WAVE 3: Sub-Bass Wave (Emerald Green #00E5A0) ====================
            // Dynamically swells and pulses with low-end sub-bass kick energy
            double bassScale = 1.0 + (bass * 2.4 * audioActivity);
            var geo3 = new StreamGeometry();
            using (var ctx = geo3.Open())
            {
                double y0 = cy +
                    h * (0.09 * bassScale) * Math.Sin(_animationTime * 1.5 + 4.2) +
                    h * (0.03 * bassScale) * Math.Sin(-_animationTime * 2.1);
                ctx.BeginFigure(new Point(0, y0), false, false);
                for (double x = step; x <= w + step; x += step)
                {
                    double y = cy +
                        h * (0.09 * bassScale) * Math.Sin(x * 0.014 + _animationTime * 1.5 + 4.2) +
                        h * (0.03 * bassScale) * Math.Sin(x * 0.038 - _animationTime * 2.1);
                    ctx.LineTo(new Point(x, y), true, false);
                }
            }
            geo3.Freeze();
            dc.DrawGeometry(null, _wave3Pen, geo3);

            // ==================== WAVE 2: Secondary Harmonic Wave (Neon Pink/Magenta #FF2A85) ====================
            // Dynamically modulates with mid-range vocal & lead melody frequencies
            double midScale = 1.0 + (mid * 2.2 * audioActivity);
            var geo2 = new StreamGeometry();
            using (var ctx = geo2.Open())
            {
                double y0 = cy +
                    h * (0.13 * midScale) * Math.Sin(-_animationTime * 2.8 + 2.0) +
                    h * (0.06 * midScale) * Math.Sin(-_animationTime * 3.2) +
                    h * 0.025 * Math.Cos(_animationTime * 1.6);
                ctx.BeginFigure(new Point(0, y0), false, false);
                for (double x = step; x <= w + step; x += step)
                {
                    double y = cy +
                        h * (0.13 * midScale) * Math.Sin(x * 0.028 - _animationTime * 2.8 + 2.0) +
                        h * (0.06 * midScale) * Math.Sin(x * 0.065 - _animationTime * 3.2) +
                        h * 0.025 * Math.Cos(x * 0.095 + _animationTime * 1.6);
                    ctx.LineTo(new Point(x, y), true, false);
                }
            }
            geo2.Freeze();
            dc.DrawGeometry(null, _wave2GlowPen, geo2);
            dc.DrawGeometry(null, _wave2MidPen, geo2);
            dc.DrawGeometry(null, _wave2CorePen, geo2);

            // ==================== WAVE 1: Primary Lead Carrier Wave (Electric Cyan & Pure Core) ====================
            // Renders the real-time live PCM audio oscilloscope waveform directly on the canvas!
            var geo1 = new StreamGeometry();
            using (var ctx = geo1.Open())
            {
                int pcmCount = waveform.Length;
                double wStep = w / Math.Max(1, pcmCount - 1);
                for (int i = 0; i < pcmCount; i++)
                {
                    double x = i * wStep;
                    float pcm = waveform[i];

                    double idleWave = h * 0.15 * Math.Sin(x * 0.022 + _animationTime * 2.5) +
                                      h * 0.06 * Math.Sin(x * 0.055 + _animationTime * 3.8) +
                                      h * 0.02 * Math.Sin(x * 0.12 + _animationTime * 5.2);

                    double realAudioWave = pcm * (h * 0.32) * (1.0 + smoothPeak * 0.6);

                    double y = cy + (realAudioWave * audioActivity) + (idleWave * (1.0 - audioActivity));

                    if (i == 0) ctx.BeginFigure(new Point(x, y), false, false);
                    else ctx.LineTo(new Point(x, y), true, false);
                }
            }
            geo1.Freeze();
            dc.DrawGeometry(null, _wave1GlowPen, geo1);
            dc.DrawGeometry(null, _wave1MidPen, geo1);
            dc.DrawGeometry(null, _wave1CorePen, geo1);

            if (_theme.FxOverlayEnabled)
            {
                DrawFloatingParticles(dc, w, h, Color.FromRgb(0, 240, 255), Color.FromRgb(255, 42, 133));
            }
        }

        private void DrawAuroraBorealis(DrawingContext dc, double w, double h)
        {
            // Arctic midnight sky - deep cosmic abyss down into polar twilight
            var arcticSky = new LinearGradientBrush(
                new GradientStopCollection
                {
                    new GradientStop(Color.FromRgb(2, 4, 10), 0.0),
                    new GradientStop(Color.FromRgb(6, 12, 24), 0.50),
                    new GradientStop(Color.FromRgb(10, 20, 38), 0.85)
                },
                new Point(0, 0), new Point(0, 1));
            dc.DrawRectangle(arcticSky, null, new Rect(0, 0, w, h));

            // Dense twinkling polar starfield
            if (_stars.Count < 90)
            {
                for (int i = 0; i < 90; i++)
                {
                    _stars.Add(new Star
                    {
                        X = _rand.NextDouble() * w,
                        Y = _rand.NextDouble() * h * 0.80,
                        Size = _rand.NextDouble() * 2.2 + 0.6,
                        Phase = _rand.NextDouble() * Math.PI * 2
                    });
                }
            }

            foreach (var star in _stars)
            {
                double twinkle = 0.3 + 0.7 * Math.Sin(_animationTime * 2.5 + star.Phase);
                byte alpha = (byte)Math.Clamp(twinkle * 255, 30, 255);
                Color sCol = (star.Phase > Math.PI) ? Color.FromArgb(alpha, 180, 255, 240) : Color.FromArgb(alpha, 255, 255, 255);
                dc.DrawRectangle(new SolidColorBrush(sCol), null, new Rect(star.X, star.Y, star.Size, star.Size));
            }

            // Layer 1: Undulating Cosmic Violet & Magenta Aurora Glow (High Altitude)
            DrawAuroraCurtain(dc, w, h,
                phaseOffset: 0.0,
                speedMultiplier: 0.6,
                topRatio: 0.06,
                heightRatio: 0.45,
                colorTop: Color.FromArgb(80, 139, 92, 246),
                colorMid: Color.FromArgb(130, 0, 229, 160),
                colorBottom: Color.FromArgb(0, 0, 229, 160));

            // Layer 2: Radiant Emerald & Electric Cyan Aurora Ribbon (Mid Atmosphere)
            DrawAuroraCurtain(dc, w, h,
                phaseOffset: 2.4,
                speedMultiplier: 0.85,
                topRatio: 0.12,
                heightRatio: 0.48,
                colorTop: Color.FromArgb(100, 0, 229, 160),
                colorMid: Color.FromArgb(180, 0, 255, 230),
                colorBottom: Color.FromArgb(0, 0, 255, 230));

            // Arctic Jagged Mountain Silhouette along bottom
            DrawArcticMountains(dc, w, h);

            if (_theme.FxOverlayEnabled)
            {
                DrawFloatingParticles(dc, w, h * 0.85, Color.FromRgb(0, 229, 160), Color.FromRgb(0, 255, 230));
            }
        }

        private void DrawAuroraCurtain(DrawingContext dc, double w, double h, double phaseOffset, double speedMultiplier, double topRatio, double heightRatio, Color colorTop, Color colorMid, Color colorBottom)
        {
            double step = 10.0;
            double time = _animationTime * speedMultiplier + phaseOffset;

            for (double x = 0; x < w; x += step)
            {
                double wave1 = Math.Sin(x * 0.007 + time) * (h * 0.09);
                double wave2 = Math.Cos(x * 0.016 - time * 0.7) * (h * 0.05);
                double yTop = h * topRatio + wave1 + wave2;

                double curtainH = h * heightRatio + Math.Sin(x * 0.012 + time * 1.1) * (h * 0.07);
                double yBottom = yTop + curtainH;

                if (curtainH <= 5) continue;

                var curtainGrad = new LinearGradientBrush(
                    new GradientStopCollection
                    {
                        new GradientStop(colorTop, 0.0),
                        new GradientStop(colorMid, 0.45),
                        new GradientStop(colorBottom, 1.0)
                    },
                    new Point(0, 0), new Point(0, 1));

                dc.DrawRectangle(curtainGrad, null, new Rect(x, yTop, step + 1.0, curtainH));
            }
        }

        private void DrawArcticMountains(DrawingContext dc, double w, double h)
        {
            double horizon = h * 0.82;
            var geo = new StreamGeometry();
            using (var ctx = geo.Open())
            {
                ctx.BeginFigure(new Point(0, h), true, true);
                ctx.LineTo(new Point(0, horizon + 20), true, false);

                double[] peaks = { 0.06, 0.16, 0.28, 0.42, 0.55, 0.70, 0.84, 0.94 };
                double[] heights = { 45, 80, 50, 95, 65, 85, 55, 75 };

                double prevX = 0;
                for (int i = 0; i < peaks.Length; i++)
                {
                    double px = w * peaks[i];
                    double py = horizon - heights[i];
                    double midX = (prevX + px) / 2;
                    ctx.LineTo(new Point(midX, horizon - 10), true, false);
                    ctx.LineTo(new Point(px, py), true, false);
                    prevX = px;
                }
                ctx.LineTo(new Point(w, horizon + 20), true, false);
                ctx.LineTo(new Point(w, h), true, false);
            }
            geo.Freeze();

            var mtnBrush = new SolidColorBrush(Color.FromRgb(3, 6, 12));
            var rimPen = new Pen(new SolidColorBrush(Color.FromArgb(130, 0, 229, 160)), 1.5);
            dc.DrawGeometry(mtnBrush, rimPen, geo);
        }

        private void DrawGrid(DrawingContext dc, double w, double h)
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(3, 3, 16)), null, new Rect(0, 0, w, h));

            var gridPen = new Pen(new SolidColorBrush(Color.FromArgb(60, 26, 26, 78)), 1);
            for (double x = 0; x < w; x += 40)
            {
                dc.DrawLine(gridPen, new Point(x, 0), new Point(x, h));
            }
            for (double y = 0; y < h; y += 40)
            {
                dc.DrawLine(gridPen, new Point(0, y), new Point(w, y));
            }

            double scanY = (_animationTime * 80.0) % h;
            var scanPen = new Pen(new SolidColorBrush(Color.FromArgb(120, 255, 0, 255)), 2);
            dc.DrawLine(scanPen, new Point(0, scanY), new Point(w, scanY));

            if (_theme.FxOverlayEnabled)
            {
                DrawFloatingParticles(dc, w, h, Color.FromRgb(255, 0, 255), Color.FromRgb(0, 255, 255));
            }
        }

        private void DrawParticles(DrawingContext dc, double w, double h)
        {
            var bgGrad = new LinearGradientBrush(
                Color.FromRgb(5, 5, 32),
                Color.FromRgb(26, 26, 78),
                new Point(0, 0), new Point(0, 1));
            dc.DrawRectangle(bgGrad, null, new Rect(0, 0, w, h));

            if (_theme.FxOverlayEnabled)
            {
                DrawFloatingParticles(dc, w, h, Color.FromRgb(108, 99, 255), Color.FromRgb(0, 229, 160));
            }
        }

        private void DrawFloatingParticles(DrawingContext dc, double w, double maxY, Color c1, Color c2)
        {
            int maxP = Math.Clamp(_theme.BgParticleCount, 5, 150);
            double baseOpacity = Math.Clamp(_theme.BgParticleOpacity, 0.05, 1.0);

            while (_particles.Count < maxP)
            {
                _particles.Add(new Particle
                {
                    X = _rand.NextDouble() * w,
                    Y = _rand.NextDouble() * maxY,
                    Vx = (_rand.NextDouble() - 0.5) * 0.8,
                    Vy = -_rand.NextDouble() * 1.2 - 0.2,
                    Size = _rand.NextDouble() * 3.0 + 1.5,
                    Alpha = _rand.NextDouble() * baseOpacity,
                    Color = _rand.NextDouble() > 0.5 ? c1 : c2
                });
            }

            for (int i = _particles.Count - 1; i >= 0; i--)
            {
                var p = _particles[i];
                p.X += p.Vx;
                p.Y += p.Vy;
                p.Alpha -= 0.003;

                if (p.Alpha <= 0 || p.Y < 0 || p.X < 0 || p.X > w)
                {
                    _particles.RemoveAt(i);
                    continue;
                }

                byte alpha = (byte)(Math.Clamp(p.Alpha, 0, 1.0) * 255);
                int brushKey = ((alpha / 8) << 24) | (p.Color.R << 16) | (p.Color.G << 8) | p.Color.B;
                if (!_particleBrushCache.TryGetValue(brushKey, out var brush))
                {
                    brush = new SolidColorBrush(Color.FromArgb(alpha, p.Color.R, p.Color.G, p.Color.B));
                    brush.Freeze();
                    _particleBrushCache[brushKey] = brush;
                }
                dc.DrawEllipse(brush, null, new Point(p.X, p.Y), p.Size, p.Size);
            }
        }

        // ===================== NEW BACKGROUND 1: RAINY FOREST =====================
        private void DrawRainyForest(DrawingContext dc, double w, double h, Dictionary<string, object>? custom = null)
        {
            Color skyCol = custom != null ? GetColorOrFallback(custom, "sky_color", "#04140D") : Color.FromRgb(3, 16, 11);
            Color treeCol = custom != null ? GetColorOrFallback(custom, "tree_color", "#08291B") : Color.FromRgb(7, 34, 23);
            Color trunkCol = custom != null ? GetColorOrFallback(custom, "trunk_color", "#15261C") : Color.FromRgb(16, 28, 20);
            Color fireflyCol = custom != null ? GetColorOrFallback(custom, "firefly_color", "#34D399") : Color.FromRgb(52, 211, 153);
            Color rainCol = custom != null ? GetColorOrFallback(custom, "rain_color", "#70C0A0") : Color.FromRgb(167, 243, 208);

            // 1. Lush deep misty forest canopy background gradient
            var forestSky = new LinearGradientBrush(
                new GradientStopCollection
                {
                    new GradientStop(Color.FromRgb(2, 8, 5), 0.0),
                    new GradientStop(skyCol, 0.35),
                    new GradientStop(Color.FromArgb(255, (byte)Math.Min(255, skyCol.R + 6), (byte)Math.Min(255, skyCol.G + 14), (byte)Math.Min(255, skyCol.B + 10)), 0.70),
                    new GradientStop(Color.FromRgb(3, 12, 8), 1.0)
                },
                new Point(0, 0), new Point(0, 1));
            forestSky.Freeze();
            dc.DrawRectangle(forestSky, null, new Rect(0, 0, w, h));

            // 2. Soft atmospheric forest light shafts (godrays filtering down through mist)
            DrawForestLightShafts(dc, w, h);

            // 3. Distant mountain ridges & far pine silhouettes in emerald haze
            DrawForestMountains(dc, w, h);

            // 4. Drifting rolling mist bands
            DrawForestMist(dc, w, h);

            // 5. Prominent standing pine / fir trees across the landscape (midground depth)
            DrawProminentPineTrees(dc, w, h, treeCol, trunkCol);

            // 6. Giant ancient framing trees with spreading branches & hanging moss (foreground)
            DrawAncientFramingTrees(dc, w, h, trunkCol, treeCol);

            // 7. Forest floor with moss mounds, fern fronds, and ground puddles
            DrawForestFloor(dc, w, h, treeCol, trunkCol);

            // 8. Angled wind-blown rain streaks & ground ripples
            DrawRainStreaks(dc, w, h, windAngle: -0.07, speedMin: 14.0, speedMax: 22.0, rainColor: rainCol);

            // 9. Bioluminescent floating fireflies / forest sprites
            DrawForestFireflies(dc, w, h, fireflyCol);
        }

        private void DrawForestLightShafts(DrawingContext dc, double w, double h)
        {
            // Soft angled sunbeams breaking through canopy mist
            double sway = Math.Sin(_animationTime * 0.4) * 15.0;
            var rayBrush = new LinearGradientBrush(
                new GradientStopCollection
                {
                    new GradientStop(Color.FromArgb(18, 52, 211, 153), 0.0),
                    new GradientStop(Color.FromArgb(8, 16, 185, 129), 0.5),
                    new GradientStop(Color.FromArgb(0, 16, 185, 129), 1.0)
                },
                new Point(0.15, 0.0), new Point(0.45, 1.0));
            rayBrush.Freeze();

            var rayGeo = new StreamGeometry();
            using (var ctx = rayGeo.Open())
            {
                ctx.BeginFigure(new Point(w * 0.08 + sway, 0), true, true);
                ctx.LineTo(new Point(w * 0.22 + sway, 0), true, false);
                ctx.LineTo(new Point(w * 0.55 + sway, h), true, false);
                ctx.LineTo(new Point(w * 0.35 + sway, h), true, false);
            }
            rayGeo.Freeze();
            dc.DrawGeometry(rayBrush, null, rayGeo);

            var rayGeo2 = new StreamGeometry();
            using (var ctx = rayGeo2.Open())
            {
                ctx.BeginFigure(new Point(w * 0.45 - sway * 0.5, 0), true, true);
                ctx.LineTo(new Point(w * 0.58 - sway * 0.5, 0), true, false);
                ctx.LineTo(new Point(w * 0.88 - sway * 0.5, h), true, false);
                ctx.LineTo(new Point(w * 0.72 - sway * 0.5, h), true, false);
            }
            rayGeo2.Freeze();
            dc.DrawGeometry(rayBrush, null, rayGeo2);
        }

        private void DrawForestMountains(DrawingContext dc, double w, double h)
        {
            double horizon = h * 0.65;
            var geo = new StreamGeometry();
            using (var ctx = geo.Open())
            {
                ctx.BeginFigure(new Point(0, h), true, true);
                ctx.LineTo(new Point(0, horizon), true, false);

                double[] peaks = { 0.12, 0.26, 0.42, 0.60, 0.76, 0.92, 1.0 };
                double[] heights = { 45, 75, 55, 95, 65, 80, 50 };

                for (int i = 0; i < peaks.Length; i++)
                {
                    double peakX = w * peaks[i];
                    double peakY = horizon - heights[i % heights.Length];
                    ctx.LineTo(new Point(peakX, peakY), true, false);
                }
                ctx.LineTo(new Point(w, h), true, false);
            }
            geo.Freeze();
            var brush = new LinearGradientBrush(Color.FromArgb(130, 6, 26, 18), Color.FromArgb(220, 3, 14, 9), new Point(0, 0), new Point(0, 1));
            brush.Freeze();
            dc.DrawGeometry(brush, null, geo);

            // Far pine silhouettes atop mountain ridges
            var farPineBrush = new SolidColorBrush(Color.FromArgb(160, 4, 18, 12));
            farPineBrush.Freeze();
            for (double x = 10; x < w; x += 22)
            {
                double seed = Math.Sin(x * 15.34) * 43758.5453;
                double pH = 20 + Math.Abs(seed % 30);
                double pW = 8 + Math.Abs(seed % 6);
                double pY = horizon - 20 - Math.Abs(seed % 45);

                var pGeo = new StreamGeometry();
                using (var pCtx = pGeo.Open())
                {
                    pCtx.BeginFigure(new Point(x, pY - pH), true, true);
                    pCtx.LineTo(new Point(x + pW, pY), true, false);
                    pCtx.LineTo(new Point(x - pW, pY), true, false);
                }
                pGeo.Freeze();
                dc.DrawGeometry(farPineBrush, null, pGeo);
            }
        }

        private void DrawProminentPineTrees(DrawingContext dc, double w, double h, Color foliageCol, Color trunkCol)
        {
            // Draw majestic, tiered evergreen trees standing tall across the scene
            // Visible high into the central viewport
            var trunkBrush = new SolidColorBrush(trunkCol);
            trunkBrush.Freeze();
            var needleBackBrush = new SolidColorBrush(foliageCol);
            needleBackBrush.Freeze();
            var needleFrontBrush = new SolidColorBrush(Color.FromRgb((byte)Math.Min(255, foliageCol.R + 8), (byte)Math.Min(255, foliageCol.G + 18), (byte)Math.Min(255, foliageCol.B + 12)));
            needleFrontBrush.Freeze();

            // Tree specifications: (X-Ratio, Height, Width, Tiers)
            (double xRatio, double treeH, double treeW, int tiers)[] pineConfigs = {
                (0.18, h * 0.62, 55, 6),
                (0.32, h * 0.48, 42, 5),
                (0.48, h * 0.55, 48, 6),
                (0.66, h * 0.68, 62, 7),
                (0.82, h * 0.52, 45, 5),
                (0.94, h * 0.58, 50, 6)
            };

            double groundLine = h * 0.92;

            foreach (var cfg in pineConfigs)
            {
                double rootX = w * cfg.xRatio;
                double treeTop = groundLine - cfg.treeH;
                double sway = Math.Sin(_animationTime * 1.5 + cfg.xRatio * 10.0) * 4.0;

                // 1. Trunk
                double tW = cfg.treeW * 0.16;
                var trunkGeo = new StreamGeometry();
                using (var tCtx = trunkGeo.Open())
                {
                    tCtx.BeginFigure(new Point(rootX - tW * 0.7, treeTop + cfg.treeH * 0.35), true, true);
                    tCtx.LineTo(new Point(rootX + tW * 0.7, treeTop + cfg.treeH * 0.35), true, false);
                    tCtx.LineTo(new Point(rootX + tW, groundLine), true, false);
                    tCtx.LineTo(new Point(rootX - tW, groundLine), true, false);
                }
                trunkGeo.Freeze();
                dc.DrawGeometry(trunkBrush, null, trunkGeo);

                // 2. Tiered needle boughs (from top to bottom)
                double tierStep = (cfg.treeH * 0.85) / cfg.tiers;
                for (int t = 0; t < cfg.tiers; t++)
                {
                    double tierProgress = (double)t / cfg.tiers;
                    double currentTop = treeTop + t * tierStep * 0.75;
                    double currentBottom = currentTop + tierStep * 1.35;
                    double currentHalfW = (cfg.treeW * 0.28) + (tierProgress * cfg.treeW * 0.72);
                    double tierSway = sway * (1.0 - tierProgress * 0.6);

                    // Tier triangle with serrated/sloped needle fronds
                    var tierGeo = new StreamGeometry();
                    using (var bCtx = tierGeo.Open())
                    {
                        bCtx.BeginFigure(new Point(rootX + tierSway, currentTop), true, true);
                        bCtx.LineTo(new Point(rootX + currentHalfW + tierSway, currentBottom), true, false);
                        // Bottom drooping center
                        bCtx.LineTo(new Point(rootX + tierSway, currentBottom - tierStep * 0.25), true, false);
                        bCtx.LineTo(new Point(rootX - currentHalfW + tierSway, currentBottom), true, false);
                    }
                    tierGeo.Freeze();
                    dc.DrawGeometry(t % 2 == 0 ? needleBackBrush : needleFrontBrush, null, tierGeo);
                }
            }
        }

        private void DrawAncientFramingTrees(DrawingContext dc, double w, double h, Color trunkCol, Color foliageCol)
        {
            var trunkBrush = new SolidColorBrush(Color.FromRgb(12, 22, 16));
            trunkBrush.Freeze();
            var barkHighlight = new Pen(new SolidColorBrush(Color.FromArgb(90, 40, 95, 65)), 2.5);
            barkHighlight.Freeze();
            var foliageBrush = new SolidColorBrush(Color.FromRgb(8, 38, 26));
            foliageBrush.Freeze();
            var mossPen = new Pen(new SolidColorBrush(Color.FromArgb(120, 52, 211, 153)), 1.5);
            mossPen.Freeze();

            double sway = Math.Sin(_animationTime * 1.2) * 5.0;

            // ==================== LEFT ANCIENT TREE & OVERHANGING BOUGHS ====================
            var leftTrunkGeo = new StreamGeometry();
            using (var ctx = leftTrunkGeo.Open())
            {
                ctx.BeginFigure(new Point(0, h), true, true);
                ctx.LineTo(new Point(0, 0), true, false);
                ctx.BezierTo(new Point(50, 20), new Point(120, 60), new Point(180, 110), true, false);
                // Lower edge of arched canopy branch
                ctx.BezierTo(new Point(130, 140), new Point(70, 160), new Point(60, h * 0.45), true, false);
                // Gnarled root base expanding outwards
                ctx.BezierTo(new Point(75, h * 0.70), new Point(110, h * 0.88), new Point(140, h), true, false);
            }
            leftTrunkGeo.Freeze();
            dc.DrawGeometry(trunkBrush, null, leftTrunkGeo);

            // Bark highlight curve along left trunk edge
            var leftBarkGeo = new StreamGeometry();
            using (var bCtx = leftBarkGeo.Open())
            {
                bCtx.BeginFigure(new Point(55, h * 0.45), false, false);
                bCtx.BezierTo(new Point(70, h * 0.70), new Point(105, h * 0.88), new Point(135, h), true, false);
            }
            leftBarkGeo.Freeze();
            dc.DrawGeometry(null, barkHighlight, leftBarkGeo);

            // Left Overarching Canopy Foliage Clustered on branches
            double[] leftLeafX = { 60, 110, 160, 210, 260 };
            double[] leftLeafY = { 50, 75, 95, 120, 140 };
            for (int i = 0; i < leftLeafX.Length; i++)
            {
                double lx = leftLeafX[i] + sway * 0.4;
                double ly = leftLeafY[i] + Math.Sin(_animationTime * 1.5 + i) * 3.0;
                dc.DrawEllipse(foliageBrush, null, new Point(lx, ly), 45, 26);

                // Hanging moss / vines dangling down from foliage
                var vinePen = new Pen(new SolidColorBrush(Color.FromArgb((byte)(110 + i * 15), 34, 197, 94)), 1.2);
                vinePen.Freeze();
                double vineLen = 30 + (i % 3) * 22;
                double vineSway = Math.Sin(_animationTime * 1.8 + i) * 6.0;
                dc.DrawLine(vinePen, new Point(lx, ly + 15), new Point(lx + vineSway, ly + 15 + vineLen));
            }

            // ==================== RIGHT ANCIENT TREE & OVERHANGING CANOPY ====================
            var rightTrunkGeo = new StreamGeometry();
            using (var ctx = rightTrunkGeo.Open())
            {
                ctx.BeginFigure(new Point(w, h), true, true);
                ctx.LineTo(new Point(w, 0), true, false);
                ctx.BezierTo(new Point(w - 40, 25), new Point(w - 110, 70), new Point(w - 170, 120), true, false);
                ctx.BezierTo(new Point(w - 120, 150), new Point(w - 60, 170), new Point(w - 55, h * 0.48), true, false);
                ctx.BezierTo(new Point(w - 65, h * 0.72), new Point(w - 95, h * 0.88), new Point(w - 125, h), true, false);
            }
            rightTrunkGeo.Freeze();
            dc.DrawGeometry(trunkBrush, null, rightTrunkGeo);

            // Right Foliage Clusters
            double[] rightLeafX = { w - 50, w - 100, w - 150, w - 200 };
            double[] rightLeafY = { 55, 80, 105, 130 };
            for (int j = 0; j < rightLeafX.Length; j++)
            {
                double rx = rightLeafX[j] - sway * 0.4;
                double ry = rightLeafY[j] + Math.Sin(_animationTime * 1.4 + j) * 3.0;
                dc.DrawEllipse(foliageBrush, null, new Point(rx, ry), 48, 28);

                // Hanging moss
                double vLen = 28 + (j % 2) * 25;
                double vSway = Math.Sin(_animationTime * 1.6 + j * 2.0) * 5.0;
                dc.DrawLine(mossPen, new Point(rx, ry + 16), new Point(rx + vSway, ry + 16 + vLen));
            }
        }

        private void DrawForestFloor(DrawingContext dc, double w, double h, Color foliageCol, Color trunkCol)
        {
            // Undulating moss mounds on forest floor
            double floorY = h * 0.88;
            var floorGeo = new StreamGeometry();
            using (var ctx = floorGeo.Open())
            {
                ctx.BeginFigure(new Point(0, h), true, true);
                ctx.LineTo(new Point(0, floorY + 10), true, false);
                ctx.BezierTo(new Point(w * 0.25, floorY - 15), new Point(w * 0.50, floorY + 20), new Point(w * 0.75, floorY - 8), true, false);
                ctx.BezierTo(new Point(w * 0.88, floorY - 18), new Point(w * 0.95, floorY + 5), new Point(w, floorY + 12), true, false);
                ctx.LineTo(new Point(w, h), true, false);
            }
            floorGeo.Freeze();
            var floorBrush = new LinearGradientBrush(Color.FromRgb(6, 26, 17), Color.FromRgb(2, 10, 6), new Point(0, 0), new Point(0, 1));
            floorBrush.Freeze();
            dc.DrawGeometry(floorBrush, null, floorGeo);

            // Fern fronds silhouettes on lower left and right
            var fernPen = new Pen(new SolidColorBrush(Color.FromArgb(160, 16, 185, 129)), 1.5);
            fernPen.Freeze();

            // Left ferns
            DrawFernCluster(dc, 60, h - 25, 35, 1);
            DrawFernCluster(dc, 120, h - 18, 42, 1);

            // Right ferns
            DrawFernCluster(dc, w - 80, h - 22, 38, -1);
            DrawFernCluster(dc, w - 140, h - 15, 32, -1);
        }

        private void DrawFernCluster(DrawingContext dc, double x, double y, double size, int dir)
        {
            var pen = new Pen(new SolidColorBrush(Color.FromArgb(140, 20, 83, 45)), 1.4);
            pen.Freeze();
            for (int f = 0; f < 5; f++)
            {
                double angle = (f * 15.0 - 30.0) * (Math.PI / 180.0) * dir;
                double fx = x + Math.Sin(angle) * size;
                double fy = y - Math.Cos(angle) * size;
                dc.DrawLine(pen, new Point(x, y), new Point(fx, fy));
            }
        }

        private void DrawForestMist(DrawingContext dc, double w, double h)
        {
            double time = _animationTime * 0.35;
            for (int i = 0; i < 3; i++)
            {
                double yCenter = h * (0.50 + i * 0.16);
                double mistH = h * 0.20;
                double wave = Math.Sin(time + i * 2.0) * 16.0;

                var mistBrush = new LinearGradientBrush(
                    new GradientStopCollection
                    {
                        new GradientStop(Color.FromArgb(0, 16, 185, 129), 0.0),
                        new GradientStop(Color.FromArgb((byte)(22 + i * 10), 52, 211, 153), 0.5),
                        new GradientStop(Color.FromArgb(0, 16, 185, 129), 1.0)
                    },
                    new Point(0, 0), new Point(0, 1));
                mistBrush.Freeze();

                dc.DrawRectangle(mistBrush, null, new Rect(0, yCenter + wave - mistH * 0.5, w, mistH));
            }
        }

        private void DrawForestFireflies(DrawingContext dc, double w, double h, Color fireflyColor)
        {
            while (_embers.Count < 35)
            {
                _embers.Add(new Ember
                {
                    X = _rand.NextDouble() * w,
                    Y = h * 0.25 + _rand.NextDouble() * (h * 0.68),
                    Vx = (_rand.NextDouble() - 0.5) * 0.7,
                    Vy = -_rand.NextDouble() * 0.6 - 0.15,
                    Size = _rand.NextDouble() * 3.5 + 2.0,
                    Alpha = _rand.NextDouble(),
                    Phase = _rand.NextDouble() * Math.PI * 2,
                    Color = fireflyColor
                });
            }

            for (int i = _embers.Count - 1; i >= 0; i--)
            {
                var f = _embers[i];
                f.X += f.Vx + Math.Sin(_animationTime * 1.5 + f.Phase) * 0.6;
                f.Y += f.Vy;

                if (f.Y < h * 0.15 || f.X < 0 || f.X > w)
                {
                    f.Y = h * 0.92;
                    f.X = _rand.NextDouble() * w;
                }

                double pulse = (Math.Sin(_animationTime * 2.5 + f.Phase) * 0.4 + 0.6);
                byte alpha = (byte)(Math.Clamp(pulse * 240, 0, 255));
                var brush = new SolidColorBrush(Color.FromArgb(alpha, f.Color.R, f.Color.G, f.Color.B));
                brush.Freeze();
                dc.DrawEllipse(brush, null, new Point(f.X, f.Y), f.Size, f.Size);

                // Soft outer glowing halo
                var halo = new RadialGradientBrush(
                    Color.FromArgb((byte)(alpha * 0.35), f.Color.R, f.Color.G, f.Color.B),
                    Color.FromArgb(0, f.Color.R, f.Color.G, f.Color.B));
                halo.Freeze();
                dc.DrawEllipse(halo, null, new Point(f.X, f.Y), f.Size * 3.5, f.Size * 3.5);
            }
        }

        // ===================== NEW BACKGROUND 2: STORMY NIGHT (COMFY HOME) =====================
        private void DrawStormyNight(DrawingContext dc, double w, double h, Dictionary<string, object>? custom = null)
        {
            Color woodCol = custom != null ? GetColorOrFallback(custom, "wood_color", "#25140A") : Color.FromRgb(34, 20, 12);
            Color candleCol = custom != null ? GetColorOrFallback(custom, "candle_color", "#FFA500") : Color.FromRgb(245, 158, 11);
            Color stormSky = custom != null ? GetColorOrFallback(custom, "storm_sky", "#080A18") : Color.FromRgb(4, 5, 15);
            Color lightningCol = custom != null ? GetColorOrFallback(custom, "lightning_color", "#D0E8FF") : Color.FromRgb(200, 225, 255);
            Color curtainCol = custom != null ? GetColorOrFallback(custom, "curtain_color", "#1C1425") : Color.FromRgb(24, 16, 32);
            Color rainCol = custom != null ? GetColorOrFallback(custom, "rain_color", "#80A0C0") : Color.FromRgb(165, 195, 235);

            // ==================== LAYER 1: OUTSIDE THROUGH THE WINDOW GLASS ====================
            // 1. Midnight stormy sky outside the window
            var skyGrad = new LinearGradientBrush(
                new GradientStopCollection
                {
                    new GradientStop(Color.FromRgb(2, 3, 10), 0.0),
                    new GradientStop(stormSky, 0.45),
                    new GradientStop(Color.FromArgb(255, (byte)(stormSky.R + 8), (byte)(stormSky.G + 8), (byte)(stormSky.B + 16)), 0.80),
                    new GradientStop(Color.FromRgb(6, 6, 16), 1.0)
                },
                new Point(0, 0), new Point(0, 1));
            skyGrad.Freeze();
            dc.DrawRectangle(skyGrad, null, new Rect(0, 0, w, h));

            // 2. Distant rolling storm clouds outside
            DrawStormClouds(dc, w, h);

            // 3. Distant wind-bent trees whipping in the howling storm outside
            DrawOutsideStormTrees(dc, w, h);

            // 4. Dynamic lightning flash and branching bolt system in the outside sky
            UpdateAndDrawLightning(dc, w, h, lightningCol);

            // 5. Torrential wind-whipped rain streaks outside the window
            DrawRainStreaks(dc, w, h, windAngle: -0.18, speedMin: 20.0, speedMax: 30.0, rainColor: rainCol);

            // ==================== LAYER 2: ON THE WINDOW GLASS PANE ====================
            // Water droplets and runlets streaming down the cold glass surface
            DrawWindowGlassDroplets(dc, w, h);

            // ==================== LAYER 3: INSIDE THE COMFY ROOM ARCHITECTURE ====================
            // 1. Cozy Fabric Curtains / Drapes drawn back on left and right sides
            DrawCozyCurtains(dc, w, h, curtainCol, candleCol);

            // 2. Architectural Wooden Window Frame, Muntins (Crossbars) & Solid Windowsill
            DrawArchitecturalWindowFrame(dc, w, h, woodCol, candleCol);

            // 3. Cozy Living Candle with flickering flame & Brass Holder sitting on the windowsill
            DrawCozyCandle(dc, w, h, candleCol);

            // 4. Hot steaming mug of tea/coffee on the windowsill
            DrawSteamingMug(dc, w, h, candleCol);

            // 5. Warm Hearth Embers lazily floating upward inside the warm room air
            DrawHearthEmbers(dc, w, h);
        }

        private void DrawStormClouds(DrawingContext dc, double w, double h)
        {
            double time = _animationTime * 0.2;
            for (int i = 0; i < 4; i++)
            {
                double cx = (w * (0.2 + i * 0.28) + Math.Sin(time + i) * 30.0) % (w + 200) - 100;
                double cy = h * (0.15 + (i % 2) * 0.12);
                var cloudBrush = new RadialGradientBrush(
                    Color.FromArgb(70, 28, 26, 54),
                    Color.FromArgb(0, 8, 9, 20));
                cloudBrush.Freeze();
                dc.DrawEllipse(cloudBrush, null, new Point(cx, cy), w * 0.4, h * 0.28);
            }
        }

        private void DrawOutsideStormTrees(DrawingContext dc, double w, double h)
        {
            // Silhouettes of distant wind-lashed pines swaying aggressively in the storm outside
            double horizon = h * 0.76;
            double windGust = Math.Sin(_animationTime * 2.8) * 14.0 + Math.Cos(_animationTime * 4.2) * 6.0;
            var treeBrush = new SolidColorBrush(Color.FromArgb(190, 4, 6, 14));
            treeBrush.Freeze();

            double[] treeXs = { w * 0.12, w * 0.28, w * 0.46, w * 0.68, w * 0.86 };
            double[] treeHs = { 85, 110, 95, 125, 90 };

            for (int i = 0; i < treeXs.Length; i++)
            {
                double tx = treeXs[i];
                double th = treeHs[i];
                double tipX = tx - 25.0 + windGust * 0.8; // wind blows leftward
                double tipY = horizon - th;

                var pineGeo = new StreamGeometry();
                using (var ctx = pineGeo.Open())
                {
                    ctx.BeginFigure(new Point(tipX, tipY), true, true);
                    ctx.LineTo(new Point(tx + 22, horizon), true, false);
                    ctx.LineTo(new Point(tx - 22, horizon), true, false);
                }
                pineGeo.Freeze();
                dc.DrawGeometry(treeBrush, null, pineGeo);
            }
        }

        private void UpdateAndDrawLightning(DrawingContext dc, double w, double h, Color boltColor)
        {
            _lightningTimer += 0.016;

            // Trigger strike every 7 to 11 seconds
            if (_lightningTimer > 7.5 && _rand.NextDouble() < 0.035)
            {
                _lightningTimer = 0;
                _lightningFlash = 1.0;

                // Build jagged lightning bolt points
                _lightningPoints.Clear();
                double startX = w * (0.25 + _rand.NextDouble() * 0.5);
                double startY = h * 0.04;
                _lightningPoints.Add(new Point(startX, startY));

                double curX = startX;
                double curY = startY;
                int segments = 8 + _rand.Next(5);
                double yStep = (h * 0.65) / segments;

                for (int s = 0; s < segments; s++)
                {
                    curX += (_rand.NextDouble() - 0.5) * (w * 0.09);
                    curY += yStep;
                    _lightningPoints.Add(new Point(curX, curY));
                }
            }

            // Decay flash
            _lightningFlash *= 0.86;

            if (_lightningFlash > 0.015)
            {
                // Full sky illumination glow outside the window
                byte glowAlpha = (byte)(Math.Clamp(_lightningFlash * 150, 0, 255));
                var flashBrush = new SolidColorBrush(Color.FromArgb(glowAlpha, boltColor.R, boltColor.G, boltColor.B));
                flashBrush.Freeze();
                dc.DrawRectangle(flashBrush, null, new Rect(0, 0, w, h));

                // Draw lightning bolt
                if (_lightningPoints.Count > 1)
                {
                    byte boltAlpha = (byte)(Math.Clamp(_lightningFlash * 255, 0, 255));
                    var outerPen = new Pen(new SolidColorBrush(Color.FromArgb((byte)(boltAlpha * 0.6), boltColor.R, boltColor.G, boltColor.B)), 5.5);
                    outerPen.Freeze();
                    var corePen = new Pen(new SolidColorBrush(Color.FromArgb(boltAlpha, 255, 255, 255)), 2.0);
                    corePen.Freeze();

                    for (int p = 0; p < _lightningPoints.Count - 1; p++)
                    {
                        dc.DrawLine(outerPen, _lightningPoints[p], _lightningPoints[p + 1]);
                        dc.DrawLine(corePen, _lightningPoints[p], _lightningPoints[p + 1]);
                    }
                }
            }
        }

        private void DrawWindowGlassDroplets(DrawingContext dc, double w, double h)
        {
            // Vertical water droplet runlets trickling down the glass pane
            var dropPen = new Pen(new SolidColorBrush(Color.FromArgb(75, 180, 210, 245)), 1.5);
            dropPen.Freeze();

            double t = _animationTime * 0.6;
            for (int i = 0; i < 12; i++)
            {
                double gx = w * (0.10 + i * 0.075);
                double gy = ((t * (25.0 + i * 8.0) + i * 95.0) % (h * 0.78));
                double dropLen = 14.0 + (i % 4) * 6.0;

                dc.DrawLine(dropPen, new Point(gx, gy), new Point(gx, gy + dropLen));
                dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(120, 210, 230, 255)), null, new Point(gx, gy + dropLen), 1.8, 2.5);
            }
        }

        private void DrawArchitecturalWindowFrame(DrawingContext dc, double w, double h, Color woodColor, Color candleColor)
        {
            // Outer wooden window casing (top, left, right)
            double frameW = 20.0;
            var woodBrush = new SolidColorBrush(woodColor);
            woodBrush.Freeze();
            var innerWoodBrush = new SolidColorBrush(Color.FromRgb((byte)Math.Max(0, woodColor.R - 10), (byte)Math.Max(0, woodColor.G - 6), (byte)Math.Max(0, woodColor.B - 4)));
            innerWoodBrush.Freeze();

            // Top Header Beam
            dc.DrawRectangle(woodBrush, null, new Rect(0, 0, w, frameW));

            // Left & Right Jambs
            dc.DrawRectangle(woodBrush, null, new Rect(0, 0, frameW, h));
            dc.DrawRectangle(woodBrush, null, new Rect(w - frameW, 0, frameW, h));

            // Window Mullions (Classic wooden crossbars dividing panes)
            double centerMullionX = w * 0.5;
            double crossMullionY = h * 0.46;
            double barThickness = 12.0;

            // Center vertical divider
            dc.DrawRectangle(innerWoodBrush, null, new Rect(centerMullionX - barThickness * 0.5, frameW, barThickness, h - frameW - 65));
            // Center horizontal crossbar
            dc.DrawRectangle(innerWoodBrush, null, new Rect(frameW, crossMullionY - barThickness * 0.5, w - frameW * 2, barThickness));

            // Mullion bevel highlight reflecting room light
            var bevelPen = new Pen(new SolidColorBrush(Color.FromArgb(60, candleColor.R, candleColor.G, candleColor.B)), 1.2);
            bevelPen.Freeze();
            dc.DrawLine(bevelPen, new Point(centerMullionX + barThickness * 0.5, frameW), new Point(centerMullionX + barThickness * 0.5, h - 65));
            dc.DrawLine(bevelPen, new Point(frameW, crossMullionY + barThickness * 0.5), new Point(w - frameW, crossMullionY + barThickness * 0.5));

            // ==================== DEEP SOLID WOODEN WINDOWSILL (BOTTOM) ====================
            double sillTop = h - 68;
            double sillH = 68;

            var sillBrush = new LinearGradientBrush(
                new GradientStopCollection
                {
                    new GradientStop(Color.FromRgb((byte)Math.Min(255, woodColor.R + 18), (byte)Math.Min(255, woodColor.G + 10), (byte)Math.Min(255, woodColor.B + 6)), 0.0),
                    new GradientStop(woodColor, 0.25),
                    new GradientStop(Color.FromRgb((byte)Math.Max(0, woodColor.R - 12), (byte)Math.Max(0, woodColor.G - 8), (byte)Math.Max(0, woodColor.B - 6)), 1.0)
                },
                new Point(0, 0), new Point(0, 1));
            sillBrush.Freeze();
            dc.DrawRectangle(sillBrush, null, new Rect(0, sillTop, w, sillH));

            // Polished wood edge highlight along sill top rim
            var sillHighlight = new Pen(new SolidColorBrush(Color.FromArgb(140, candleColor.R, candleColor.G, candleColor.B)), 2.0);
            sillHighlight.Freeze();
            dc.DrawLine(sillHighlight, new Point(0, sillTop), new Point(w, sillTop));
        }

        private void DrawCozyCurtains(DrawingContext dc, double w, double h, Color curtainColor, Color candleColor)
        {
            // Plush, cozy fabric curtains framing the left and right window borders
            var curtainBrush = new LinearGradientBrush(
                Color.FromArgb(245, curtainColor.R, curtainColor.G, curtainColor.B),
                Color.FromArgb(230, (byte)Math.Max(0, curtainColor.R - 10), (byte)Math.Max(0, curtainColor.G - 6), (byte)Math.Max(0, curtainColor.B - 12)),
                new Point(0, 0), new Point(1, 0));
            curtainBrush.Freeze();

            var foldPen = new Pen(new SolidColorBrush(Color.FromArgb(50, candleColor.R, candleColor.G, candleColor.B)), 1.5);
            foldPen.Freeze();

            // Left curtain (tied back)
            var leftCurtainGeo = new StreamGeometry();
            using (var ctx = leftCurtainGeo.Open())
            {
                ctx.BeginFigure(new Point(0, 0), true, true);
                ctx.LineTo(new Point(85, 0), true, false);
                ctx.BezierTo(new Point(70, h * 0.35), new Point(45, h * 0.55), new Point(55, h * 0.65), true, false);
                ctx.BezierTo(new Point(70, h * 0.75), new Point(80, h * 0.88), new Point(90, h - 68), true, false);
                ctx.LineTo(new Point(0, h - 68), true, false);
            }
            leftCurtainGeo.Freeze();
            dc.DrawGeometry(curtainBrush, null, leftCurtainGeo);
            dc.DrawLine(foldPen, new Point(35, 0), new Point(28, h - 68));

            // Right curtain (tied back, catches warm candle glow)
            var rightCurtainGeo = new StreamGeometry();
            using (var ctx = rightCurtainGeo.Open())
            {
                ctx.BeginFigure(new Point(w, 0), true, true);
                ctx.LineTo(new Point(w - 85, 0), true, false);
                ctx.BezierTo(new Point(w - 70, h * 0.35), new Point(w - 45, h * 0.55), new Point(w - 55, h * 0.65), true, false);
                ctx.BezierTo(new Point(w - 70, h * 0.75), new Point(w - 80, h * 0.88), new Point(w - 90, h - 68), true, false);
                ctx.LineTo(new Point(w, h - 68), true, false);
            }
            rightCurtainGeo.Freeze();
            dc.DrawGeometry(curtainBrush, null, rightCurtainGeo);
            dc.DrawLine(foldPen, new Point(w - 35, 0), new Point(w - 28, h - 68));
        }

        private void DrawCozyCandle(DrawingContext dc, double w, double h, Color candleColor)
        {
            // Placed warmly on the windowsill in lower-right corner
            double cx = w * 0.84;
            double cy = h - 68; // resting on windowsill top

            // 1. Brass Candleholder Saucer & Ring Handle
            var brassBrush = new SolidColorBrush(Color.FromRgb(180, 130, 40));
            brassBrush.Freeze();
            dc.DrawEllipse(brassBrush, null, new Point(cx, cy + 6), 26, 7);

            // Handle loop
            var handlePen = new Pen(brassBrush, 2.5);
            handlePen.Freeze();
            dc.DrawEllipse(null, handlePen, new Point(cx + 25, cy + 4), 6, 8);

            // 2. Wax Candle Pillar
            double waxW = 14;
            double waxH = 34;
            var waxBrush = new LinearGradientBrush(Color.FromRgb(245, 240, 225), Color.FromRgb(220, 205, 180), new Point(0, 0), new Point(1, 0));
            waxBrush.Freeze();
            dc.DrawRectangle(waxBrush, null, new Rect(cx - waxW * 0.5, cy - waxH + 6, waxW, waxH));

            // Wax drip down pillar
            dc.DrawEllipse(waxBrush, null, new Point(cx - waxW * 0.25, cy - waxH + 16), 2.5, 4.5);

            // 3. Candle Wick
            var wickPen = new Pen(new SolidColorBrush(Color.FromRgb(50, 40, 30)), 1.5);
            wickPen.Freeze();
            dc.DrawLine(wickPen, new Point(cx, cy - waxH + 6), new Point(cx, cy - waxH));

            // 4. Living, Dancing Candle Flame
            double flicker = Math.Sin(_animationTime * 8.5) * 2.2 + Math.Cos(_animationTime * 14.0) * 1.2;
            double flameTipX = cx + flicker * 0.5;
            double flameTipY = cy - waxH - 18 + Math.Abs(flicker) * 0.5;
            double flameCenterY = cy - waxH - 8;

            // Outer flame glow (Amber/Orange)
            var flameOuter = new RadialGradientBrush(
                new GradientStopCollection
                {
                    new GradientStop(Color.FromArgb(255, 255, 250, 220), 0.0),
                    new GradientStop(Color.FromArgb(240, 251, 191, 36), 0.35),
                    new GradientStop(Color.FromArgb(200, 234, 88, 12), 0.75),
                    new GradientStop(Color.FromArgb(0, 234, 88, 12), 1.0)
                });
            flameOuter.Freeze();
            dc.DrawEllipse(flameOuter, null, new Point(flameTipX, flameCenterY), 7.5, 13.0);

            // Brilliant white/gold inner flame core
            var flameCore = new SolidColorBrush(Color.FromRgb(255, 255, 250));
            flameCore.Freeze();
            dc.DrawEllipse(flameCore, null, new Point(flameTipX, flameCenterY + 3), 2.8, 5.5);

            // 5. Expansive Warm Candle Ambient Room Glow
            // Washes over the windowsill, window frame, and curtains with rich cozy amber light
            double glowPulse = Math.Sin(_animationTime * 5.0) * 0.05 + 0.95;
            var ambientRoomGlow = new RadialGradientBrush(
                new GradientStopCollection
                {
                    new GradientStop(Color.FromArgb((byte)(165 * glowPulse), candleColor.R, candleColor.G, candleColor.B), 0.0),
                    new GradientStop(Color.FromArgb((byte)(90 * glowPulse), 234, 88, 12), 0.35),
                    new GradientStop(Color.FromArgb((byte)(35 * glowPulse), 180, 83, 9), 0.65),
                    new GradientStop(Color.FromArgb(0, 180, 83, 9), 1.0)
                });
            ambientRoomGlow.Center = new Point(cx / w, cy / h);
            ambientRoomGlow.GradientOrigin = new Point(cx / w, cy / h);
            ambientRoomGlow.RadiusX = 0.55;
            ambientRoomGlow.RadiusY = 0.55;
            ambientRoomGlow.Freeze();
            dc.DrawRectangle(ambientRoomGlow, null, new Rect(0, 0, w, h));
        }

        private void DrawSteamingMug(DrawingContext dc, double w, double h, Color candleColor)
        {
            // Cozy ceramic tea/coffee mug sitting next to the candle on the wooden sill
            double mx = w * 0.75;
            double my = h - 68;

            var mugBrush = new SolidColorBrush(Color.FromRgb(45, 55, 72));
            mugBrush.Freeze();
            var mugRimPen = new Pen(new SolidColorBrush(Color.FromArgb(140, candleColor.R, candleColor.G, candleColor.B)), 1.2);
            mugRimPen.Freeze();

            // Mug Body
            dc.DrawRectangle(mugBrush, null, new Rect(mx - 10, my - 22, 20, 22));
            dc.DrawLine(mugRimPen, new Point(mx - 10, my - 22), new Point(mx + 10, my - 22));

            // Mug Handle
            var handlePen = new Pen(mugBrush, 2.5);
            handlePen.Freeze();
            dc.DrawEllipse(null, handlePen, new Point(mx - 11, my - 11), 4, 6);

            // Animated gentle wisps of white steam curling upwards into the warm air
            var steamPen = new Pen(new SolidColorBrush(Color.FromArgb(65, 255, 255, 255)), 1.2);
            steamPen.Freeze();
            double st = _animationTime * 1.8;
            for (int s = 0; s < 3; s++)
            {
                double sx = mx - 4 + s * 4 + Math.Sin(st + s * 2.0) * 3.5;
                double sy1 = my - 25;
                double sy2 = my - 45 - s * 5;
                dc.DrawLine(steamPen, new Point(sx, sy1), new Point(sx + Math.Cos(st + s) * 3.0, sy2));
            }
        }

        private void DrawHearthEmbers(DrawingContext dc, double w, double h)
        {
            while (_embers.Count < 30)
            {
                _embers.Add(new Ember
                {
                    X = w * (0.75 + _rand.NextDouble() * 0.25),
                    Y = h * (0.85 + _rand.NextDouble() * 0.15),
                    Vx = -(_rand.NextDouble() * 0.8 + 0.2),
                    Vy = -(_rand.NextDouble() * 1.5 + 0.5),
                    Size = _rand.NextDouble() * 3.5 + 1.5,
                    Alpha = _rand.NextDouble(),
                    Phase = _rand.NextDouble() * Math.PI * 2,
                    Color = _rand.NextDouble() > 0.5 ? Color.FromRgb(245, 158, 11) : Color.FromRgb(239, 68, 68)
                });
            }

            for (int i = _embers.Count - 1; i >= 0; i--)
            {
                var e = _embers[i];
                e.X += e.Vx + Math.Sin(_animationTime * 2.0 + e.Phase) * 0.4;
                e.Y += e.Vy;
                e.Alpha -= 0.007;

                if (e.Alpha <= 0 || e.Y < h * 0.4 || e.X < 0)
                {
                    e.X = w * (0.78 + _rand.NextDouble() * 0.22);
                    e.Y = h * (0.88 + _rand.NextDouble() * 0.12);
                    e.Alpha = 0.8 + _rand.NextDouble() * 0.2;
                }

                byte a = (byte)(Math.Clamp(e.Alpha * 240, 0, 255));
                var brush = new SolidColorBrush(Color.FromArgb(a, e.Color.R, e.Color.G, e.Color.B));
                brush.Freeze();
                dc.DrawEllipse(brush, null, new Point(e.X, e.Y), e.Size, e.Size);
            }
        }

        // ===================== NEW BACKGROUND 3: CYBERPUNK TOKYO RAIN =====================
        private void DrawCyberpunkTokyoRain(DrawingContext dc, double w, double h, Dictionary<string, object>? custom = null)
        {
            Color rainCol = custom != null ? GetColorOrFallback(custom, "rain_color", "#F43F5E") : Color.FromRgb(236, 72, 153);

            // 1. Neo-Tokyo Cyber Sky
            var cyberSky = new LinearGradientBrush(
                new GradientStopCollection
                {
                    new GradientStop(Color.FromRgb(3, 4, 14), 0.0),
                    new GradientStop(Color.FromRgb(9, 10, 30), 0.45),
                    new GradientStop(Color.FromRgb(15, 12, 42), 0.72),
                    new GradientStop(Color.FromRgb(6, 7, 18), 1.0)
                },
                new Point(0, 0), new Point(0, 1));
            cyberSky.Freeze();
            dc.DrawRectangle(cyberSky, null, new Rect(0, 0, w, h));

            // 2. Skyscraper skyline silhouettes with lit window matrices
            DrawCyberCitySkyline(dc, w, h);

            // 3. Glowing neon holographic signs & billboards
            DrawNeonBillboards(dc, w, h);

            // 4. Wet asphalt mirror reflections on the street
            DrawWetStreetReflections(dc, w, h);

            // 5. Diagonal neon-illuminated rain streaks
            DrawRainStreaks(dc, w, h, windAngle: -0.12, speedMin: 16.0, speedMax: 25.0, rainColor: rainCol);
        }

        private void DrawCyberCitySkyline(DrawingContext dc, double w, double h)
        {
            double horizon = h * 0.72;
            var towerBrush = new SolidColorBrush(Color.FromRgb(8, 9, 24));
            towerBrush.Freeze();

            double[] towerWidths = { 55, 75, 45, 85, 60, 95, 50, 70, 80, 65 };
            double[] towerHeights = { 140, 210, 170, 250, 180, 220, 150, 240, 190, 160 };

            double curX = 0;
            int idx = 0;
            while (curX < w + 60)
            {
                double tw = towerWidths[idx % towerWidths.Length];
                double th = towerHeights[idx % towerHeights.Length];
                double topY = horizon - th;

                dc.DrawRectangle(towerBrush, null, new Rect(curX, topY, tw, th + 50));

                // Red aircraft warning beacon on top of tall towers
                if (th > 180)
                {
                    double blink = Math.Sin(_animationTime * 5.0 + idx);
                    if (blink > 0.1)
                    {
                        var beaconBrush = new SolidColorBrush(Color.FromRgb(239, 68, 68));
                        beaconBrush.Freeze();
                        dc.DrawEllipse(beaconBrush, null, new Point(curX + tw * 0.5, topY - 3), 2.5, 2.5);
                    }
                }

                // Grid of illuminated windows
                for (double wy = topY + 15; wy < horizon - 20; wy += 14)
                {
                    for (double wx = curX + 8; wx < curX + tw - 8; wx += 11)
                    {
                        double lit = Math.Sin(wx * 37.1 + wy * 19.3);
                        if (lit > 0.45)
                        {
                            Color winColor = lit > 0.8 ? Color.FromRgb(6, 182, 212) : (lit > 0.65 ? Color.FromRgb(251, 191, 36) : Color.FromRgb(236, 72, 153));
                            var winBrush = new SolidColorBrush(Color.FromArgb(180, winColor.R, winColor.G, winColor.B));
                            winBrush.Freeze();
                            dc.DrawRectangle(winBrush, null, new Rect(wx, wy, 4, 6));
                        }
                    }
                }

                curX += tw + 4;
                idx++;
            }
        }

        private void DrawNeonBillboards(DrawingContext dc, double w, double h)
        {
            double horizon = h * 0.72;

            // Billboard 1: Neon Magenta / Hot Pink billboard
            double b1X = w * 0.18;
            double b1Y = horizon - 190;
            var pinkPen = new Pen(new SolidColorBrush(Color.FromRgb(236, 72, 153)), 2.5);
            pinkPen.Freeze();
            var pinkGlow = new RadialGradientBrush(Color.FromArgb(120, 236, 72, 153), Color.FromArgb(0, 236, 72, 153));
            pinkGlow.Freeze();
            dc.DrawRectangle(pinkGlow, null, new Rect(b1X - 20, b1Y - 15, 100, 70));
            dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(200, 15, 12, 35)), pinkPen, new Rect(b1X, b1Y, 60, 40));

            // Billboard 2: Holographic Cyan Prism Beacon
            double b2X = w * 0.70;
            double b2Y = horizon - 220;
            var cyanPen = new Pen(new SolidColorBrush(Color.FromRgb(6, 182, 212)), 2.0);
            cyanPen.Freeze();
            var cyanGlow = new RadialGradientBrush(Color.FromArgb(110, 6, 182, 212), Color.FromArgb(0, 6, 182, 212));
            cyanGlow.Freeze();
            dc.DrawRectangle(cyanGlow, null, new Rect(b2X - 25, b2Y - 20, 110, 80));
            dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(190, 8, 20, 40)), cyanPen, new Rect(b2X, b2Y, 60, 36));
        }

        private void DrawWetStreetReflections(DrawingContext dc, double w, double h)
        {
            double streetTop = h * 0.72;
            double streetH = h - streetTop;

            // Dark wet asphalt base
            var asphalt = new LinearGradientBrush(
                Color.FromRgb(10, 11, 26),
                Color.FromRgb(5, 6, 14),
                new Point(0, 0), new Point(0, 1));
            asphalt.Freeze();
            dc.DrawRectangle(asphalt, null, new Rect(0, streetTop, w, streetH));

            // Neon puddles reflecting pink and cyan light with watery shimmer
            double shimmer = Math.Sin(_animationTime * 3.0) * 4.0;

            // Pink reflection streak
            var pinkReflect = new LinearGradientBrush(
                new GradientStopCollection
                {
                    new GradientStop(Color.FromArgb(90, 236, 72, 153), 0.0),
                    new GradientStop(Color.FromArgb(40, 236, 72, 153), 0.5),
                    new GradientStop(Color.FromArgb(0, 236, 72, 153), 1.0)
                },
                new Point(0, 0), new Point(0, 1));
            pinkReflect.Freeze();
            dc.DrawRectangle(pinkReflect, null, new Rect(w * 0.17 + shimmer, streetTop + 2, 70, streetH * 0.75));

            // Cyan reflection streak
            var cyanReflect = new LinearGradientBrush(
                new GradientStopCollection
                {
                    new GradientStop(Color.FromArgb(90, 6, 182, 212), 0.0),
                    new GradientStop(Color.FromArgb(40, 6, 182, 212), 0.5),
                    new GradientStop(Color.FromArgb(0, 6, 182, 212), 1.0)
                },
                new Point(0, 0), new Point(0, 1));
            cyanReflect.Freeze();
            dc.DrawRectangle(cyanReflect, null, new Rect(w * 0.69 - shimmer, streetTop + 2, 75, streetH * 0.8));
        }

        // Shared dynamic rain streak drawing
        private void DrawRainStreaks(DrawingContext dc, double w, double h, double windAngle, double speedMin, double speedMax, Color rainColor)
        {
            int maxDrops = 130;
            while (_rainDrops.Count < maxDrops)
            {
                _rainDrops.Add(new RainDrop
                {
                    X = _rand.NextDouble() * (w + 150) - 50,
                    Y = _rand.NextDouble() * h,
                    Speed = speedMin + _rand.NextDouble() * (speedMax - speedMin),
                    Length = 14 + _rand.NextDouble() * 18,
                    Alpha = 0.25 + _rand.NextDouble() * 0.5,
                    Thickness = 1.0 + _rand.NextDouble() * 0.8,
                    Color = rainColor
                });
            }

            for (int i = 0; i < _rainDrops.Count; i++)
            {
                var drop = _rainDrops[i];
                drop.X += windAngle * drop.Speed;
                drop.Y += drop.Speed;

                if (drop.Y > h)
                {
                    drop.Y = -20;
                    drop.X = _rand.NextDouble() * (w + 150) - 50;

                    // Spawn ripple near bottom
                    if (_rand.NextDouble() > 0.65 && _ripples.Count < 20)
                    {
                        _ripples.Add(new Ripple
                        {
                            X = drop.X,
                            Y = h * 0.88 + _rand.NextDouble() * (h * 0.11),
                            Radius = 1.0,
                            MaxRadius = 6.0 + _rand.NextDouble() * 10.0,
                            Alpha = 0.5,
                            Color = rainColor
                        });
                    }
                }

                byte a = (byte)(Math.Clamp(drop.Alpha * 255, 0, 255));
                var pen = new Pen(new SolidColorBrush(Color.FromArgb(a, drop.Color.R, drop.Color.G, drop.Color.B)), drop.Thickness);
                pen.Freeze();
                dc.DrawLine(pen, new Point(drop.X, drop.Y), new Point(drop.X + windAngle * drop.Length, drop.Y + drop.Length));
            }

            // Draw expanding ripples
            for (int r = _ripples.Count - 1; r >= 0; r--)
            {
                var rip = _ripples[r];
                rip.Radius += 0.45;
                rip.Alpha -= 0.025;
                if (rip.Alpha <= 0 || rip.Radius >= rip.MaxRadius)
                {
                    _ripples.RemoveAt(r);
                    continue;
                }
                byte ra = (byte)(Math.Clamp(rip.Alpha * 200, 0, 255));
                var ripPen = new Pen(new SolidColorBrush(Color.FromArgb(ra, rip.Color.R, rip.Color.G, rip.Color.B)), 1.0);
                ripPen.Freeze();
                dc.DrawEllipse(null, ripPen, new Point(rip.X, rip.Y), rip.Radius * 2.0, rip.Radius * 0.7);
            }
        }
    }
}
