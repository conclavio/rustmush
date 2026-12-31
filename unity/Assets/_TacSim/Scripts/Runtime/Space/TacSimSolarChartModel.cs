using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using TacSim.Core;
using TacSim.World;
using UnityEngine;

namespace TacSim.Space
{
    public sealed class SolarChartVantage
    {
        public string Port = string.Empty;
        public string Body = string.Empty;
        public string Hull = string.Empty;
        /// <summary>`loaded` is for the player's own ship, which lies at this port. Otherwise it is for a full hold, as `full` is.</summary>
        public bool IsAboard;
        public double PayloadKg;
        /// <summary>What the port is where the ship lies, or null.</summary>
        public TacSimPlaceAbout About;
    }

    public sealed class SolarChartBody
    {
        public string Id = string.Empty;
        public string Label = string.Empty;
        public string Glyph = "?";
        public string ParentId;
        public double RadiusAu;
        public double LonDeg;
        public double LatDeg;
        public double XAu;
        public double YAu;
        public double ZAu;
        /// <summary>In days of the game, or null when the server does not say.</summary>
        public double? PeriodDays;
        public bool Here;
        public double? FromHereAu;
        public double? LagSeconds;
    }

    public sealed class SolarChartLeg
    {
        public string From = string.Empty;
        public string To = string.Empty;
    }

    public sealed class SolarChartPassage
    {
        public double TotalSeconds;
        public double BurnTonnes;
        public double CrewDays;
    }

    public sealed class SolarChartDirect
    {
        public double Km;
        public double TotalSeconds;
        public double BurnTonnes;
    }

    public sealed class SolarChartRoute
    {
        public string To = string.Empty;
        public string Venue = string.Empty;
        public string Body = string.Empty;
        /// <summary>What an order names. The server's <see cref="To"/> is the port's name, as in "Stickney Yards".</summary>
        public string PortId => string.IsNullOrEmpty(Venue) ? To : Venue;
        public readonly List<SolarChartLeg> Legs = new List<SolarChartLeg>();
        /// <summary>Now, at the load of <see cref="SolarChartVantage"/>, or null when it cannot be planned.</summary>
        public SolarChartPassage Loaded;
        /// <summary>Now, with a full hold and the fuel for that trip. A trade run is of this one.</summary>
        public SolarChartPassage Full;
        /// <summary>The cargo of <see cref="Full"/>, or null when it is not said.</summary>
        public double? FullCargoTonnes;
        public SolarChartDirect Direct;
        /// <summary>What the port or site is, or null.</summary>
        public TacSimPlaceAbout About;
    }

    public sealed class SolarChartWindowDay
    {
        public int OffsetDays;
        public double TotalSeconds;
        public double BurnTonnes;
    }

    public sealed class SolarChartWindow
    {
        public string To = string.Empty;
        public SolarChartPassage Now;
        public SolarChartWindowDay Fastest;
        public SolarChartWindowDay Cheapest;
        public SolarChartWindowDay Worst;

        /// <summary>
        /// Nothing is won by waiting: the sky stands still, or the slowest day takes as long and burns as much as the fastest. A site on the
        /// same body has a slowest day in 365 days with the same figures.
        /// </summary>
        public bool IsTheSameEveryDay => Fastest == null || (Worst != null && Fastest.TotalSeconds == Worst.TotalSeconds && Fastest.BurnTonnes == Worst.BurnTonnes);
    }

    /// <summary>
    /// Decoded `sky.chart` solar system keyframe + server-parity logarithmic radial &amp; 3D tilted
    /// ecliptic projection math (mirrors `crates/tacsim/src/port/chart_panel.rs` and `web/src/lib/chart.ts`).
    /// </summary>
    public sealed partial class TacSimSolarChartFrame
    {
        public const double DefaultKneeR0Au = 0.3;
        public const double DefaultAuMax = 10.0;
        public const double AuPerLightMinute = 0.1202393;
        public const double KmPerAu = 149597871.0;
        public static readonly int[] LagRingMinutes = { 3, 6, 12, 24 };

        public string Date = string.Empty;
        public double IcNow;
        public string Model = string.Empty;
        public double RatePermille;
        public string ScaleKind = "log";
        public double ScaleAuMax = DefaultAuMax;
        public double ScaleR0Au = DefaultKneeR0Au;

        public SolarChartVantage Vantage = new SolarChartVantage();
        public readonly List<SolarChartBody> Bodies = new List<SolarChartBody>();
        public readonly List<SolarChartRoute> Routes = new List<SolarChartRoute>();
        public readonly List<SolarChartWindow> Windows = new List<SolarChartWindow>();

        public static TacSimSolarChartFrame FromJson(JsonNode raw)
        {
            if (raw == null || !raw.IsObject)
                return null;

            JsonNode c = raw["chart"].IsObject ? raw["chart"] : raw;
            if (!c.IsObject)
                return null;

            // Accept any object containing a `bodies` array or `vantage` block.
            if (!c["bodies"].IsArray && !c["vantage"].IsObject)
                return null;

            var frame = new TacSimSolarChartFrame
            {
                Date = c.Str("date", string.Empty),
                IcNow = c.Double("ic_now", 0.0),
                Model = c.Str("model", string.Empty),
                RatePermille = c.Double("rate_permille", 0.0)
            };

            JsonNode v = c["vantage"];
            if (v.IsObject)
            {
                frame.Vantage = new SolarChartVantage
                {
                    Port = v.Str("port", string.Empty),
                    Body = v.Str("body", string.Empty),
                    Hull = v.Str("hull", string.Empty),
                    IsAboard = v.Str("load", string.Empty) == "aboard",
                    PayloadKg = v.Double("payload_kg", 0.0),
                    About = TacSimPlaceAbout.Of(v)
                };
            }

            JsonNode sc = c["scale"];
            if (sc.IsObject)
            {
                frame.ScaleKind = sc.Str("kind", "log");
                double auMax = sc.Double("au_max", DefaultAuMax);
                double r0 = sc.Double("r0_au", DefaultKneeR0Au);
                frame.ScaleAuMax = auMax > 0.0 ? auMax : DefaultAuMax;
                frame.ScaleR0Au = r0 > 0.0 ? r0 : DefaultKneeR0Au;
            }

            var bodiesArr = c["bodies"].AsArray();
            if (bodiesArr != null)
            {
                for (int i = 0; i < bodiesArr.Count; i++)
                {
                    JsonNode bn = bodiesArr[i];
                    if (!bn.IsObject) continue;
                    string id = bn.Str("id", string.Empty);
                    if (string.IsNullOrEmpty(id)) continue;

                    string glyph = bn.Str("glyph", "?");
                    if (glyph.Length > 1) glyph = glyph.Substring(0, 1);

                    string parent = bn.ContainsKey("parent") && bn["parent"].Kind == JsonKind.String
                        ? bn.Str("parent", string.Empty)
                        : null;
                    if (string.IsNullOrEmpty(parent)) parent = null;

                    double? fromHere = bn.ContainsKey("from_here_au") && !bn["from_here_au"].IsNull
                        ? (double?)bn.Double("from_here_au", 0.0)
                        : null;
                    double? lagS = bn.ContainsKey("lag_s") && !bn["lag_s"].IsNull
                        ? (double?)bn.Double("lag_s", 0.0)
                        : null;

                    frame.Bodies.Add(new SolarChartBody
                    {
                        Id = id,
                        Label = bn.Str("label", id),
                        Glyph = string.IsNullOrEmpty(glyph) ? "?" : glyph,
                        ParentId = parent,
                        RadiusAu = bn.Double("r_au", 0.0),
                        LonDeg = bn.Double("lon_deg", 0.0),
                        LatDeg = bn.Double("lat_deg", 0.0),
                        XAu = bn.Double("x_au", 0.0),
                        YAu = bn.Double("y_au", 0.0),
                        ZAu = bn.Double("z_au", 0.0),
                        PeriodDays = bn["period_days"].IsNumber ? bn.Double("period_days", 0.0) : (double?)null,
                        Here = bn.Bool("here", false),
                        FromHereAu = fromHere,
                        LagSeconds = lagS
                    });
                }
            }

            var routesArr = c["routes"].AsArray();
            if (routesArr != null)
            {
                for (int i = 0; i < routesArr.Count; i++)
                {
                    JsonNode rn = routesArr[i];
                    if (!rn.IsObject) continue;
                    string to = rn.Str("to", string.Empty);
                    if (string.IsNullOrEmpty(to)) continue;

                    var r = new SolarChartRoute
                    {
                        To = to,
                        Venue = rn.Str("venue", string.Empty),
                        Body = rn.Str("body", string.Empty),
                        Loaded = ParsePassage(rn["loaded"]),
                        Full = ParsePassage(rn["full"]),
                        FullCargoTonnes = rn["full"].IsObject && rn["full"]["cargo_t"].IsNumber ? rn["full"].Double("cargo_t") : (double?)null,
                        About = TacSimPlaceAbout.Of(rn)
                    };

                    JsonNode dir = rn["direct"];
                    if (dir.IsObject)
                    {
                        r.Direct = new SolarChartDirect
                        {
                            Km = dir.Double("km", 0.0),
                            TotalSeconds = dir.Double("total_s", 0.0),
                            BurnTonnes = dir.Double("burn_t", 0.0)
                        };
                    }

                    var legsArr = rn["legs"].AsArray();
                    if (legsArr != null)
                    {
                        for (int k = 0; k < legsArr.Count; k++)
                        {
                            JsonNode ln = legsArr[k];
                            if (!ln.IsObject) continue;
                            string from = ln.Str("from", string.Empty);
                            string legTo = ln.Str("to", string.Empty);
                            if (!string.IsNullOrEmpty(from) && !string.IsNullOrEmpty(legTo))
                                r.Legs.Add(new SolarChartLeg { From = from, To = legTo });
                        }
                    }

                    frame.Routes.Add(r);
                }
            }

            var winArr = c["window"].AsArray();
            if (winArr != null)
            {
                for (int i = 0; i < winArr.Count; i++)
                {
                    JsonNode wn = winArr[i];
                    if (!wn.IsObject) continue;
                    string to = wn.Str("to", string.Empty);
                    var now = ParsePassage(wn["now"]);
                    if (string.IsNullOrEmpty(to) || now == null) continue;

                    frame.Windows.Add(new SolarChartWindow
                    {
                        To = to,
                        Now = now,
                        Fastest = ParseWindowDay(wn["fastest"]),
                        Cheapest = ParseWindowDay(wn["cheapest"]),
                        Worst = ParseWindowDay(wn["worst"])
                    });
                }
            }

            return frame;
        }

        private static SolarChartPassage ParsePassage(JsonNode node)
        {
            if (node == null || !node.IsObject) return null;
            return new SolarChartPassage
            {
                TotalSeconds = node.Double("total_s", 0.0),
                BurnTonnes = node.Double("burn_t", 0.0),
                CrewDays = node.Double("crew_days", 0.0)
            };
        }

        private static SolarChartWindowDay ParseWindowDay(JsonNode node)
        {
            if (node == null || !node.IsObject) return null;
            return new SolarChartWindowDay
            {
                OffsetDays = node.Int("offset_days", 0),
                TotalSeconds = node.Double("total_s", 0.0),
                BurnTonnes = node.Double("burn_t", 0.0)
            };
        }

        public SolarChartBody FindBody(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            for (int i = 0; i < Bodies.Count; i++)
            {
                if (string.Equals(Bodies[i].Id, id, StringComparison.OrdinalIgnoreCase))
                    return Bodies[i];
            }
            return null;
        }

        public SolarChartBody FindHereBody()
        {
            for (int i = 0; i < Bodies.Count; i++)
            {
                if (Bodies[i].Here) return Bodies[i];
            }
            return FindBody(Vantage.Body);
        }

        /// <summary>
        /// The route to a port, by its id or its name, or else the first route to a body. The body that the
        /// ship is at means none of its ports.
        /// </summary>
        public SolarChartRoute FindRouteForBodyOrPort(string bodyOrPort)
        {
            if (string.IsNullOrEmpty(bodyOrPort)) return null;
            bool Is(string name) => string.Equals(name, bodyOrPort, StringComparison.OrdinalIgnoreCase);
            return Routes.Find(r => Is(r.Venue) || Is(r.To))
                ?? (Is(Vantage.Body) ? null : Routes.Find(r => Is(r.Body)))
                ?? Routes.Find(r => r.To != null && r.To.IndexOf(bodyOrPort, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        public SolarChartWindow FindWindowForPort(string portId)
        {
            if (string.IsNullOrEmpty(portId)) return null;
            for (int i = 0; i < Windows.Count; i++)
            {
                if (string.Equals(Windows[i].To, portId, StringComparison.OrdinalIgnoreCase))
                    return Windows[i];
            }
            return null;
        }

        /// <summary>
        /// Server-parity logarithmic radial scale (`ln(1 + r/r0) / ln(1 + au_max/r0)` clamped to `[0, 1]`).
        /// </summary>
        public static double RadialFraction(double rAu, double auMax, double r0Au = DefaultKneeR0Au)
        {
            if (auMax <= 0.0 || rAu <= 0.0 || r0Au <= 0.0)
                return 0.0;
            double denom = Math.Log(1.0 + auMax / r0Au);
            if (denom <= 1e-9) return 0.0;
            return Math.Min(1.0, Math.Log(1.0 + rAu / r0Au) / denom);
        }

        /// <summary>
        /// Projects an ecliptic point `(rAu, lonDeg, latDeg)` onto a normalized `[0, 1] x [0, 1]` orrery canvas
        /// with optional 3D perspective tilt (`tiltDeg` in `0..68`), orbit yaw (`yawDeg`), zoom, and pan.
        /// Also outputs the un-lifted ecliptic foot point (`footUv`) so 3D view can draw vertical inclination stems.
        /// </summary>
        public Vector2 ProjectEclipticToUv(
            double rAu,
            double lonDeg,
            double latDeg,
            float zoom,
            Vector2 panUv,
            float tiltDeg,
            float yawDeg,
            out Vector2 footUv)
        {
            float f = (float)RadialFraction(rAu, ScaleAuMax, ScaleR0Au);
            float theta = (float)((lonDeg + yawDeg) * Math.PI / 180.0);
            float xPlane = f * Mathf.Cos(theta);
            float yPlane = f * Mathf.Sin(theta);

            float tiltRad = Mathf.Clamp(tiltDeg, 0f, 68f) * Mathf.Deg2Rad;
            float cosTilt = Mathf.Cos(tiltRad);
            float sinTilt = Mathf.Sin(tiltRad);

            // Subtle depth foreshortening when tilted into 3D holo-table view
            float persp = 1.0f / (1.0f - yPlane * sinTilt * 0.22f);
            float scale = 0.45f * Mathf.Clamp(zoom, 0.55f, 3.5f) * persp;

            float fx = 0.5f + panUv.x + xPlane * scale;
            float fy = 0.5f + panUv.y + yPlane * cosTilt * scale;
            footUv = new Vector2(fx, fy);

            // Exaggerate small ecliptic latitudes gently in 3D tilted mode so inclined orbits (Mercury/Ceres) read clearly
            float zLift = f * Mathf.Sin((float)(latDeg * Math.PI / 180.0)) * 2.2f * sinTilt * scale;
            return new Vector2(fx, fy + zLift);
        }

        public Vector2 ProjectBodyToUv(
            SolarChartBody body,
            float zoom,
            Vector2 panUv,
            float tiltDeg,
            float yawDeg,
            out Vector2 footUv)
        {
            if (body == null)
            {
                footUv = new Vector2(0.5f, 0.5f);
                return footUv;
            }
            return ProjectEclipticToUv(body.RadiusAu, body.LonDeg, body.LatDeg, zoom, panUv, tiltDeg, yawDeg, out footUv);
        }

        /// <summary>
        /// Projects a heliocentric body into the 3D Bridge Holo-Tank cylinder (`maxRadiusM` horizontal, `maxVertM` vertical).
        /// </summary>
        public Vector3 ProjectBodyToBridgeHoloTank(SolarChartBody body, float maxRadiusM = 0.68f, float maxVertM = 0.30f)
        {
            if (body == null) return Vector3.zero;
            float f = (float)RadialFraction(body.RadiusAu, ScaleAuMax, ScaleR0Au);
            float theta = (float)(body.LonDeg * Math.PI / 180.0);
            float x = f * Mathf.Cos(theta) * maxRadiusM;
            float z = f * Mathf.Sin(theta) * maxRadiusM;
            float y = Mathf.Clamp(f * Mathf.Sin((float)(body.LatDeg * Math.PI / 180.0)) * 2.4f * maxRadiusM, -maxVertM, maxVertM);
            return new Vector3(x, y, z);
        }

        /// <summary>
        /// Samples a closed light-lag ring `minutes` of light away from the current `here` body,
        /// warped through the logarithmic scale and active 3D tilt/yaw/zoom/pan transform.
        /// </summary>
        public List<Vector2> ComputeLagRingUv(int minutes, float zoom, Vector2 panUv, float tiltDeg, float yawDeg, int steps = 96)
        {
            var pts = new List<Vector2>(steps + 1);
            var here = FindHereBody();
            if (here == null || minutes <= 0) return pts;

            double lonRad = here.LonDeg * Math.PI / 180.0;
            double hx = here.RadiusAu * Math.Cos(lonRad);
            double hy = here.RadiusAu * Math.Sin(lonRad);
            double radiusAu = minutes * AuPerLightMinute;

            for (int i = 0; i <= steps; i++)
            {
                double a = (2.0 * Math.PI * i) / steps;
                double wx = hx + radiusAu * Math.Cos(a);
                double wy = hy + radiusAu * Math.Sin(a);
                double r = Math.Sqrt(wx * wx + wy * wy);
                double lon = Math.Atan2(wy, wx) * 180.0 / Math.PI;
                pts.Add(ProjectEclipticToUv(r, lon, 0.0, zoom, panUv, tiltDeg, yawDeg, out _));
            }
            return pts;
        }

        public List<Vector2> ComputeRoutePolylineUv(SolarChartRoute route, float zoom, Vector2 panUv, float tiltDeg, float yawDeg)
        {
            var pts = new List<Vector2>();
            if (route == null) return pts;
            for (int i = 0; i < route.Legs.Count; i++)
            {
                var leg = route.Legs[i];
                var fromBody = FindBody(leg.From);
                var toBody = FindBody(leg.To);
                if (i == 0 && fromBody != null)
                    pts.Add(ProjectBodyToUv(fromBody, zoom, panUv, tiltDeg, yawDeg, out _));
                if (toBody != null)
                    pts.Add(ProjectBodyToUv(toBody, zoom, panUv, tiltDeg, yawDeg, out _));
            }
            return pts;
        }

        public SolarChartBody FindNearestPrimaryBody(Vector2 clickUv, float zoom, Vector2 panUv, float tiltDeg, float yawDeg, float maxDistUv = 0.06f)
        {
            SolarChartBody best = null;
            float bestDistSq = maxDistUv * maxDistUv;
            for (int i = 0; i < Bodies.Count; i++)
            {
                var b = Bodies[i];
                if (!string.IsNullOrEmpty(b.ParentId)) continue;
                Vector2 uv = ProjectBodyToUv(b, zoom, panUv, tiltDeg, yawDeg, out _);
                float dx = uv.x - clickUv.x;
                float dy = uv.y - clickUv.y;
                float dSq = dx * dx + dy * dy;
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    best = b;
                }
            }
            return best;
        }

        public static string FormatHours(double totalSeconds)
        {
            return (totalSeconds / 3600.0).ToString("0.0", CultureInfo.InvariantCulture) + " h";
        }

        public static string FormatLightLag(double seconds)
        {
            if (seconds < 0.0) seconds = 0.0;
            int m = (int)Math.Floor(seconds / 60.0);
            int s = (int)Math.Floor(seconds % 60.0);
            return $"{m}m {s:00}s";
        }

        /// <summary>
        /// Wave 215: Classifies practical Belt comms link regime from one-way light lag.
        /// </summary>
        public static string ClassifySignalDelay(double oneWayLagSeconds)
        {
            double lag = Math.Max(0.0, oneWayLagSeconds);
            if (lag < 2.0) return "Real-Time Voice";
            if (lag < 60.0) return "Delayed Voice";
            if (lag < 600.0) return "Async Relay";
            return "Deep-Space Packet";
        }

        /// <summary>
        /// Wave 215: Compact one-way + round-trip signal-delay summary matching Web &amp; SSH TUI.
        /// </summary>
        public static string FormatSignalDelaySummary(double oneWayLagSeconds)
        {
            double lag = Math.Max(0.0, oneWayLagSeconds);
            string oneWay = FormatLightLag(lag);
            string rtt = FormatLightLag(lag * 2.0);
            string regime = ClassifySignalDelay(lag);
            return $"{oneWay} one-way · {rtt} RTT [{regime}]";
        }

        /// <summary>
        /// Wave 215: Summarizes fuel/time savings of waiting for the cheapest/fastest 1-year launch
        /// window versus departing today (`Now`).
        /// </summary>
        public static string FormatLaunchWindowSavings(SolarChartWindow win)
        {
            if (win == null || win.Now == null) return string.Empty;
            if (win.Fastest == null && win.Cheapest == null)
                return "Constant sky — launch cost identical any day";

            var parts = new List<string>(2);
            if (win.Cheapest != null)
            {
                double fuelSaved = win.Now.BurnTonnes - win.Cheapest.BurnTonnes;
                if (fuelSaved >= 0.5)
                {
                    parts.Add(string.Format(
                        CultureInfo.InvariantCulture,
                        "Save {0:0.0}t fuel in +{1}d",
                        fuelSaved,
                        win.Cheapest.OffsetDays));
                }
            }
            if (win.Fastest != null)
            {
                double hrsSaved = (win.Now.TotalSeconds - win.Fastest.TotalSeconds) / 3600.0;
                if (hrsSaved >= 0.5)
                {
                    parts.Add(string.Format(
                        CultureInfo.InvariantCulture,
                        "Save {0:0.0}h transit in +{1}d",
                        hrsSaved,
                        win.Fastest.OffsetDays));
                }
            }
            return parts.Count > 0 ? string.Join(" · ", parts) : "Optimal launch window now";
        }

        public string BuildHeadingText()
        {
            string motion = Math.Abs(RatePermille) < 0.001
                ? "constant"
                : $"moving ({RatePermille.ToString("0.#", CultureInfo.InvariantCulture)}‰)";
            string portPart = !string.IsNullOrEmpty(Vantage.Port) ? Vantage.Port : "orbit";
            string bodyPart = !string.IsNullOrEmpty(Vantage.Body) ? Vantage.Body : "sol";
            return $"SOLAR CHART  //  {Date}  [{Model}; {motion}]  —  Vantage: {portPart.ToUpperInvariant()} ({bodyPart.ToUpperInvariant()})";
        }

        public string BuildBodyAndRouteDossier(SolarChartBody body, SolarChartRoute route)
        {
            var sb = new StringBuilder(384);
            if (body != null)
            {
                sb.AppendFormat(CultureInfo.InvariantCulture, "<b>{0}</b> ({1})\n", body.Label.ToUpperInvariant(), body.Id);
                sb.AppendFormat(CultureInfo.InvariantCulture, "Orbit: <b>{0:0.000} AU</b>  |  Lon {1:0.0}°  Lat {2:+0.0;-0.0;0.0}°\n",
                    body.RadiusAu, body.LonDeg, body.LatDeg);
                if (body.PeriodDays is > 0.0)
                    sb.AppendFormat(CultureInfo.InvariantCulture, "Period: {0:0.0} d\n", body.PeriodDays);

                if (body.Here || !body.FromHereAu.HasValue)
                {
                    sb.Append("<color=#F2C94C>Status: CURRENT VANTAGE BODY</color>\n");
                }
                else
                {
                    string lag = body.LagSeconds.HasValue ? FormatLightLag(body.LagSeconds.Value) : "—";
                    sb.AppendFormat(CultureInfo.InvariantCulture, "Range: <b>{0:0.000} AU</b>  |  Light Lag: <b>{1}</b>\n",
                        body.FromHereAu.Value, lag);
                    if (body.LagSeconds.HasValue)
                    {
                        string rtt = FormatLightLag(body.LagSeconds.Value * 2.0);
                        string regime = ClassifySignalDelay(body.LagSeconds.Value);
                        string col = body.LagSeconds.Value < 60.0 ? "#66EE99" : (body.LagSeconds.Value < 600.0 ? "#FFCC66" : "#FF9966");
                        sb.AppendFormat(CultureInfo.InvariantCulture, "Comms: <b>{0} RTT</b>  [<color={1}>{2}</color>]\n", rtt, col, regime);
                    }
                }

                // List any moons orbiting this body
                var moons = new List<string>();
                for (int i = 0; i < Bodies.Count; i++)
                {
                    if (string.Equals(Bodies[i].ParentId, body.Id, StringComparison.OrdinalIgnoreCase))
                        moons.Add(Bodies[i].Label);
                }
                if (moons.Count > 0)
                    sb.Append("Moons: ").Append(string.Join(", ", moons)).Append('\n');
            }

            if (route != null)
            {
                sb.AppendFormat(CultureInfo.InvariantCulture, "\n<color=#F2C94C><b>CLEARED PASSAGE -> {0}</b></color>\n", route.To.ToUpperInvariant());
                if (route.Legs.Count > 0)
                {
                    var hops = new List<string>(route.Legs.Count + 1) { route.Legs[0].From };
                    for (int i = 0; i < route.Legs.Count; i++) hops.Add(route.Legs[i].To);
                    sb.Append("Legs: ").Append(string.Join(" -> ", hops)).Append('\n');
                }
                string hull = string.IsNullOrEmpty(Vantage.Hull) ? "hull" : Vantage.Hull.Replace("tacsim.unit.", string.Empty);
                void Passage(string load, SolarChartPassage it) => sb.Append(it != null
                    ? string.Format(CultureInfo.InvariantCulture, "{0}: <b>{1}</b> | Burn <b>{2:0.0} t</b> | {3:0.0} crew-d\n", load, FormatHours(it.TotalSeconds), it.BurnTonnes, it.CrewDays)
                    : $"<color=#FF8866>{load}: not plannable.</color>\n");
                if (Vantage.IsAboard) Passage($"At her load now ({Math.Floor(Vantage.PayloadKg / 1000.0)} t on {hull})", route.Loaded);
                Passage(Vantage.IsAboard ? "With a full hold" : $"{hull} with a full hold", route.Full);
                if (route.Direct != null)
                {
                    sb.AppendFormat(CultureInfo.InvariantCulture,
                        "Direct chord ({0:0.000} AU): {1} | Burn {2:0.0} t\n",
                        route.Direct.Km / KmPerAu,
                        FormatHours(route.Direct.TotalSeconds),
                        route.Direct.BurnTonnes);
                }

                var win = FindWindowForPort(route.To);
                if (win != null)
                {
                    sb.Append("\n<color=#66DDFF><b>1-YEAR LAUNCH WINDOW, WITH A FULL HOLD</b></color>\n");
                    if (win.Fastest == null)
                    {
                        sb.Append("Constant sky — launch cost is identical any day.\n");
                    }
                    else
                    {
                        sb.AppendFormat(CultureInfo.InvariantCulture, "Fastest (+{0}d): {1} | {2:0.0} t burn\n",
                            win.Fastest.OffsetDays, FormatHours(win.Fastest.TotalSeconds), win.Fastest.BurnTonnes);
                        if (win.Cheapest != null)
                        {
                            sb.AppendFormat(CultureInfo.InvariantCulture, "Cheapest (+{0}d): {1} | {2:0.0} t burn\n",
                                win.Cheapest.OffsetDays, FormatHours(win.Cheapest.TotalSeconds), win.Cheapest.BurnTonnes);
                        }
                        if (win.Worst != null)
                        {
                            sb.AppendFormat(CultureInfo.InvariantCulture, "Worst (+{0}d): {1} | {2:0.0} t burn\n",
                                win.Worst.OffsetDays, FormatHours(win.Worst.TotalSeconds), win.Worst.BurnTonnes);
                        }
                        string savings = FormatLaunchWindowSavings(win);
                        if (!string.IsNullOrEmpty(savings))
                            sb.AppendFormat(CultureInfo.InvariantCulture, "<color=#88EEAA>Window vs Now: {0}</color>\n", savings);
                    }
                }
            }

            return sb.ToString().TrimEnd();
        }
    }
}
