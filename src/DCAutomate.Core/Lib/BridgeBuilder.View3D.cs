using System;
using System.Collections.Generic;
using System.Linq;
using DCAutomate.Core;

namespace DCAutomate.Lib
{
    // The 3D view: an azimuth / elevation camera onto the bridge, drawn as
    // lines and one face (the deck) in the window's own pixels.
    public sealed partial class BridgeBuilder
    {
        /// <summary>cam: where the view looks from - degrees round and up, pixels per metre, the pan, and the point looked at.</summary>
        public sealed class Camera
        {
            public double Az = -35, El = 25, S = 1, Px, Py, Cx, Cy, Cz;
        }

        public Camera Cam { get; private set; }
        public Drawing V3 { get; private set; }
        /// <summary>The line under the 3D view: what the pointer is on.</summary>
        public string Info3d { get; private set; }
        /// <summary>The pointer over the 3D view: "grab", "pointer", "move" or "grabbing".</summary>
        public string Cursor3d { get; private set; }

        private double _v3w = 480, _v3h = 600;

        private sealed class Prim
        {
            public bool Poly;
            public double[][] Pts;              // the deck's corners
            public double[] A, B;               // a line's ends
            public string Color, Dash, Role;
            public double W, Near;
            public Bridge.Member M;
        }

        private sealed class Drag
        {
            public double Sx, Sy, Az, El, Px, Py;
            public bool Pan, Moved;
            public int Button;
        }

        private List<Prim> _prims = new List<Prim>();
        private Drag _drag;

        /// <summary>
        /// The room the 3D view has, in pixels: it is drawn again to fit it
        /// (the camera stays where it is).
        /// </summary>
        public void V3Size(double width, double height)
        {
            Do(() =>
            {
                _v3w = Math.Max(10, width);
                _v3h = Math.Max(10, height);
                Draw3d();
            });
        }

        private double[] Proj(double[] p)
        {
            double a = Cam.Az * Math.PI / 180, e = Cam.El * Math.PI / 180;
            double x = p[0] - Cam.Cx, y = p[1] - Cam.Cy, z = p[2] - Cam.Cz;
            double xx = x * Math.Cos(a) + y * Math.Sin(a), u = -x * Math.Sin(a) + y * Math.Cos(a);
            double up = z * Math.Cos(e) + u * Math.Sin(e), near = z * Math.Sin(e) - u * Math.Cos(e);
            return new[] { _v3w / 2 + Cam.Px + xx * Cam.S, _v3h / 2 + Cam.Py - up * Cam.S, near };
        }

        /// <summary>world3(m): the member as built - less any end cuts - lifted onto the slope.</summary>
        private double[][] World3(Bridge.Member m)
        {
            Bridge.Frame ef = Model.Ef;
            var c = Bridge.CutPoints(m);
            return new[]
            {
                new[] { c.a.Item1, c.a.Item2, ef.Z0 + ef.Gradient * c.a.Item1 + c.a.Item3 },
                new[] { c.b.Item1, c.b.Item2, ef.Z0 + ef.Gradient * c.b.Item1 + c.b.Item3 },
            };
        }

        private double[][] PostCorners() { return new[] { new[] { 0, F.TL }, new[] { 0, F.TR }, new[] { F.Span, F.TL }, new[] { F.Span, F.TR } }; }

        private List<double[]> Pts3()
        {
            var res = new List<double[]>();
            if (Model == null) return res;
            Bridge.Frame ef = Model.Ef;
            double half = F.PostSize / 2;
            foreach (Bridge.Member m in Model.Members)
            {
                double[][] w = World3(m);
                res.Add(w[0]);
                res.Add(w[1]);
            }
            foreach (double[] p in PostCorners())
            {
                res.Add(new[] { p[0] - half, p[1] - HalfT(), ef.Z0 + ef.Gradient * p[0] });
                res.Add(new[] { p[0] + half, p[1] + HalfT(), ef.Z0 + ef.Gradient * p[0] + Model.Zt });
            }
            return res;
        }

        private void Fit3d()
        {
            if (Cam == null) Cam = new Camera();
            List<double[]> pts = Pts3();
            if (pts.Count == 0)
            {
                Draw3d();
                return;
            }
            double[] lo = { double.PositiveInfinity, double.PositiveInfinity, double.PositiveInfinity },
                     hi = { double.NegativeInfinity, double.NegativeInfinity, double.NegativeInfinity };
            foreach (double[] p in pts)
                for (int i = 0; i < 3; i++)
                {
                    lo[i] = Math.Min(lo[i], p[i]);
                    hi[i] = Math.Max(hi[i], p[i]);
                }
            Cam.Cx = (lo[0] + hi[0]) / 2;
            Cam.Cy = (lo[1] + hi[1]) / 2;
            Cam.Cz = (lo[2] + hi[2]) / 2;
            Cam.S = 1;
            Cam.Px = 0;
            Cam.Py = 0;
            double x0 = double.PositiveInfinity, y0 = double.PositiveInfinity, x1 = double.NegativeInfinity, y1 = double.NegativeInfinity;
            foreach (double[] p in pts)
            {
                double[] q = Proj(p);
                x0 = Math.Min(x0, q[0]);
                x1 = Math.Max(x1, q[0]);
                y0 = Math.Min(y0, q[1]);
                y1 = Math.Max(y1, q[1]);
            }
            Cam.S = Math.Max(0.5, Math.Min(400, Math.Min((_v3w - 60) / Math.Max(1, x1 - x0), (_v3h - 60) / Math.Max(1, y1 - y0))));
            Cam.Px = -((x0 + x1) / 2 - _v3w / 2) * Cam.S;
            Cam.Py = -((y0 + y1) / 2 - _v3h / 2) * Cam.S;
            Draw3d();
        }

        private static string ColorOf(string role)
        {
            return role == "diagonal" || role == "bracing" ? "#8a9bb0" : role == "stiffener" ? "#b36b00" : role == "railing" ? "#2e7d32" : "#3a4a5c";
        }

        private void Draw3d()
        {
            if (Cam == null) Cam = new Camera();
            var v3 = new Drawing { Id = "v3" };
            V3 = v3;
            _prims = new List<Prim>();
            if (Model == null) return;
            Bridge.Frame ef = Model.Ef;
            double half = F.PostSize / 2, top = N(Design.Get("deck_top_offset_m"));
            // deck as a face
            Func<double, double> dz = s => ef.Z0 + ef.Gradient * s + top;
            double[][] deckPts =
            {
                Proj(new[] { Model.D0, Model.DeckTl, dz(Model.D0) }), Proj(new[] { Model.D1, Model.DeckTl, dz(Model.D1) }),
                Proj(new[] { Model.D1, Model.DeckTr, dz(Model.D1) }), Proj(new[] { Model.D0, Model.DeckTr, dz(Model.D0) }),
            };
            var deckPrim = new Prim { Poly = true, Pts = deckPts, Near = deckPts.Aggregate(0.0, (a, q) => a + q[2]) / 4, Role = "deck" };
            _prims.Add(deckPrim);
            // posts as boxes (12 edges)
            foreach (double[] p in PostCorners())
            {
                double z0 = ef.Z0 + ef.Gradient * p[0], z1 = z0 + Model.Zt;
                var c = new List<double[]>();
                foreach (int[] d in new[] { new[] { -1, -1 }, new[] { 1, -1 }, new[] { 1, 1 }, new[] { -1, 1 } })
                    c.Add(new[] { p[0] + d[0] * half, p[1] + d[1] * HalfT() });
                for (int i = 0; i < 4; i++)
                {
                    double[] a = c[i], b = c[(i + 1) % 4];
                    foreach (var e in new[] { (a, z0, b, z0), (a, z1, b, z1), (a, z0, a, z1) })
                    {
                        double[] q1 = Proj(new[] { e.Item1[0], e.Item1[1], e.Item2 }), q2 = Proj(new[] { e.Item3[0], e.Item3[1], e.Item4 });
                        _prims.Add(new Prim { A = q1, B = q2, Color = "var(--post)", W = 3, Near = (q1[2] + q2[2]) / 2, Role = "post" });
                    }
                }
            }
            foreach (Bridge.Member m in Model.Members)
            {
                double[][] w = World3(m);
                double[] q1 = Proj(w[0]), q2 = Proj(w[1]);
                _prims.Add(new Prim
                {
                    A = q1, B = q2, Color = ColorOf(m.Role),
                    W = (m.Role == "top_chord" || m.Role == "bottom_chord") ? 4 : (m.Role == "railing" || m.Role == "stiffener") ? 1.5 : 2.2,
                    Near = (q1[2] + q2[2]) / 2, M = m, Role = TRole(m), Dash = m.Role == "stiffener" ? "5 3" : null,
                });
            }
            // far first; the members under the deck are drawn before the deck when seen from
            // above (the deck hides them) and after it when seen from below
            bool fromAbove = Math.Sin(Cam.El * Math.PI / 180) > 0;
            foreach (Prim p in _prims)
                if (!p.Poly && p.M != null && (p.M.Role == "crossbeam" || p.M.Role == "bracing" || p.M.Role == "stringer" || p.M.Role == "stiffener"))
                    p.Near = deckPrim.Near + (fromAbove ? -1e-3 : 1e-3);
            _prims = _prims.OrderBy(p => p.Near).ToList();      // as the page's sort: equal ones stay in their order
            foreach (Prim p in _prims)
            {
                if (p.Poly)
                {
                    var flat = new double[p.Pts.Length * 2];
                    for (int i = 0; i < p.Pts.Length; i++)
                    {
                        flat[2 * i] = p.Pts[i][0];
                        flat[2 * i + 1] = p.Pts[i][1];
                    }
                    El(v3, "polygon", A("points", flat, "fill", "var(--deck)", "opacity", 0.96, "stroke", "#a08a60"));
                }
                else
                {
                    Node l = Line(v3, p.A[0], p.A[1], p.B[0], p.B[1], p.Color, p.W, A("stroke-dasharray", p.Dash));
                    if (p.M != null)
                    {
                        l.Member = p.M.Key;
                        if (Selected == p.M.Key) l.Set("stroke", "var(--sel)");
                    }
                }
            }
            // axis note
            El(v3, "text", A("x", 8, "y", _v3h - 8, "font-size", 11, "class", "lbl"),
               "az " + Num(Js.Round(Cam.Az)) + " el " + Num(Js.Round(Cam.El)) + " - " + Num(Model.Members.Count) + " members");
        }

        private static double DistSeg(double x, double y, double[] a, double[] b)
        {
            double dx = b[0] - a[0], dy = b[1] - a[1], len = dx * dx + dy * dy;
            double t = len != 0 ? Math.Max(0, Math.Min(1, ((x - a[0]) * dx + (y - a[1]) * dy) / len)) : 0;
            return Js.Hypot(x - (a[0] + t * dx), y - (a[1] + t * dy));
        }

        private static bool PointInPoly(double x, double y, double[][] poly)
        {
            bool c = false;
            for (int i = 0, j = poly.Length - 1; i < poly.Length; j = i++)
            {
                double xi = poly[i][0], yi = poly[i][1], xj = poly[j][0], yj = poly[j][1];
                if (((yi > y) != (yj > y)) && (x < (xj - xi) * (y - yi) / (yj - yi) + xi)) c = !c;
            }
            return c;
        }

        /// <summary>pick3d: the member within 8 pixels of the point, the one drawn last first; else the deck under it.</summary>
        private Prim Pick3d(double x, double y)
        {
            Prim best = null;
            double bd = 8;
            for (int i = _prims.Count - 1; i >= 0; i--)
            {
                Prim p = _prims[i];
                if (p.Poly || p.M == null) continue;
                double d = DistSeg(x, y, p.A, p.B);
                if (d < bd)
                {
                    bd = d;
                    best = p;
                }
            }
            if (best != null) return best;
            Prim deck = _prims.FirstOrDefault(p => p.Poly);
            return deck != null && PointInPoly(x, y, deck.Pts) ? deck : null;
        }

        private static double Wrap180(double a) { return ((a + 180) % 360 + 360) % 360 - 180; }

        /// <summary>
        /// The pointer went down in the 3D view (x, y from its top left corner):
        /// button 0 left, 1 middle, 2 right. Dragging orbits; with the right or
        /// middle button, or Shift held, it pans.
        /// </summary>
        public void V3Down(double x, double y, int button, bool shift)
        {
            Do(() =>
            {
                CloseRadial();
                ClosePop();
                _drag = new Drag { Sx = x, Sy = y, Az = Cam.Az, El = Cam.El, Px = Cam.Px, Py = Cam.Py, Pan = button == 2 || button == 1 || shift, Button = button };
            });
        }

        /// <summary>The pointer moved over the 3D view.</summary>
        public void V3Move(double x, double y)
        {
            if (_drag == null)
            {
                Prim h = Pick3d(x, y);
                string cursor = h != null ? "pointer" : "grab";
                string info = h == null ? "Hover a member to see what it is; right-click it for its family."
                            : h.M != null ? ROLES[TRole(h.M)] + " " + h.M.Key + " - " + TypeName(TRole(h.M)) + " - " + Fmt(Len3(h.M), 2) + " m"
                            : "Deck - " + TypeName("deck");
                if (cursor == Cursor3d && info == Info3d) return;
                Do(() =>
                {
                    Cursor3d = cursor;
                    Info3d = info;
                });
                return;
            }
            double dx = x - _drag.Sx, dy = y - _drag.Sy;
            if (!_drag.Moved && Js.Hypot(dx, dy) <= 3) return;
            Do(() =>
            {
                _drag.Moved = true;
                if (_drag.Pan)
                {
                    Cam.Px = _drag.Px + dx;
                    Cam.Py = _drag.Py + dy;
                }
                else
                {
                    Cam.Az = Wrap180(_drag.Az - dx * 0.5);
                    Cam.El = Wrap180(_drag.El + dy * 0.5);
                }
                Cursor3d = _drag.Pan ? "move" : "grabbing";
                Draw3d();
            });
        }

        /// <summary>
        /// The pointer came up in the 3D view (x, y in the view; wx, wy the
        /// same point in the window, where a ring would open). Without a drag
        /// it was a click: it picks a member out, and a right click (or Ctrl)
        /// opens its ring - or the view's own, on nothing.
        /// </summary>
        public void V3Up(double x, double y, double wx, double wy, bool ctrl)
        {
            Do(() =>
            {
                Drag d = _drag;
                _drag = null;
                Cursor3d = "grab";
                if (d == null || d.Moved) return;
                Prim h = Pick3d(x, y);
                if (d.Button == 2 || ctrl)
                {
                    if (h != null)
                    {
                        Selected = h.M != null ? h.M.Key : null;
                        string role = h.Role;
                        Render();
                        MemberRing(role, wx, wy);
                    }
                    else
                        OpenRadial(wx, wy, "3D view", new List<RingItem>
                        {
                            Item("Fit", Fit3d), Item("Iso", () => Look(-35, 25)), Item("From below", () => Look(-35, -30)), Item("Side", () => Look(0, 0)),
                        });
                    return;
                }
                Selected = h != null && h.M != null ? h.M.Key : null;
                Render();
            });
        }

        /// <summary>
        /// The drag was taken away before the pointer came up (another window
        /// came to the front): it ends where it is, and is no click.
        /// </summary>
        public void V3Cancel()
        {
            if (_drag == null) return;
            Do(() =>
            {
                _drag = null;
                Cursor3d = "grab";
            });
        }

        /// <summary>The wheel turned over the 3D view (deltaY as a browser gives it: 100 a notch, down positive): zooms about the pointer.</summary>
        public void V3Wheel(double x, double y, double deltaY)
        {
            Do(() =>
            {
                double ns = Math.Max(0.5, Math.Min(400, Cam.S * Math.Exp(-deltaY * 0.0016))), g = ns / Cam.S;
                Cam.Px = x - _v3w / 2 - (x - _v3w / 2 - Cam.Px) * g;
                Cam.Py = y - _v3h / 2 - (y - _v3h / 2 - Cam.Py) * g;
                Cam.S = ns;
                Draw3d();
            });
        }

        private void Look(double az, double el)
        {
            Cam.Az = az;
            Cam.El = el;
            Fit3d();
        }

        /// <summary>The buttons over the 3D view.</summary>
        public void Fit() { Do(Fit3d); }
        public void Iso() { Do(() => Look(-35, 25)); }
        public void Under() { Do(() => Look(-35, -30)); }
    }
}
