using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

namespace DuckVoxelGame
{
    internal struct Vec3
    {
        public float X, Y, Z;
        public Vec3(float x, float y, float z) { X = x; Y = y; Z = z; }
    }

    internal struct Box3
    {
        public float MinX, MinY, MinZ, MaxX, MaxY, MaxZ;
        public Color Color, TopColor, SideColor;

        public Box3(float minX, float minY, float minZ, float maxX, float maxY, float maxZ, Color color)
        {
            MinX = minX; MinY = minY; MinZ = minZ;
            MaxX = maxX; MaxY = maxY; MaxZ = maxZ;
            Color = color;
            TopColor = Shade(color, 1.15f);
            SideColor = Shade(color, 0.72f);
        }

        private static Color Shade(Color c, float f)
        {
            return Color.FromArgb(255, Clamp(c.R * f), Clamp(c.G * f), Clamp(c.B * f));
        }

        private static int Clamp(float v)
        {
            if (v < 0f) return 0;
            if (v > 255f) return 255;
            return (int)v;
        }
    }

    internal struct RenderQuad
    {
        public PointF[] Pts;
        public float Depth;
        public Color Color;
    }

    internal sealed class GameForm : Form
    {
        private const int RenderW = 320;
        private const int RenderH = 180;
        private const float DuckHeight = 1.00f;
        private const float FovScale = 165f;

        private readonly Bitmap _fb;
        private readonly Timer _timer;
        private readonly HashSet<Keys> _keys = new HashSet<Keys>();
        private readonly List<Box3> _world = new List<Box3>();

        private Vec3 _duckPos = new Vec3(0f, 0.5f, 0f);
        private float _duckVelY = 0f;
        private bool _grounded = false;
        private float _duckYaw = 0f;
        private float _walkPhase = 0f;

        private float _camYaw = 0.7f;
        private float _camPitch = 0.45f;
        private float _camDist = 9.0f;

        private bool _mouseDown = false;
        private bool _dragging = false;
        private MouseButtons _downButton = MouseButtons.None;
        private Point _downPos;
        private Point _lastMouse;
        private DateTime _lastTick;
        private int _lastQuadCount = 0;

        private int _fpsFrames = 0;
        private double _fpsTimer = 0.0;
        private float _currentFps = 0f;

        public GameForm()
        {
            Text = "8-Bit Duck Voxel Game (Build/Break)";
            ClientSize = new Size(960, 540);
            DoubleBuffered = true;
            KeyPreview = true;

            _fb = new Bitmap(RenderW, RenderH);
            BuildWorld();

            _lastTick = DateTime.UtcNow;
            _timer = new Timer();
            _timer.Interval = 16;
            _timer.Tick += OnTick;
            _timer.Start();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_timer != null) _timer.Dispose();
                if (_fb != null) _fb.Dispose();
            }
            base.Dispose(disposing);
        }

        private void BuildWorld()
        {
            for (int x = -8; x <= 8; x++)
            {
                for (int z = -8; z <= 8; z++)
                {
                    Color c = ((x + z) & 1) == 0
                        ? Color.FromArgb(118, 204, 72)
                        : Color.FromArgb(94, 180, 60);
                    _world.Add(new Box3(x - 0.5f, -0.5f, z - 0.5f, x + 0.5f, 0.5f, z + 0.5f, c));
                }
            }

            _world.Add(new Box3(-3.5f, 0.5f, -3.5f, -2.5f, 1.5f, -2.5f, Color.FromArgb(245, 224, 92)));
            _world.Add(new Box3(-2.5f, 0.5f, -3.5f, -1.5f, 2.5f, -2.5f, Color.FromArgb(120, 205, 250)));
            _world.Add(new Box3(3.5f, 0.5f, 3.5f, 4.5f, 1.5f, 4.5f, Color.FromArgb(240, 110, 110)));
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            _keys.Add(e.KeyCode);
            if (e.KeyCode == Keys.Space && _grounded)
            {
                _duckVelY = 7.6f;
                _grounded = false;
            }
            base.OnKeyDown(e);
        }

        protected override void OnKeyUp(KeyEventArgs e) { _keys.Remove(e.KeyCode); base.OnKeyUp(e); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left || e.Button == MouseButtons.Right)
            {
                _mouseDown = true;
                _dragging = false;
                _downButton = e.Button;
                _downPos = e.Location;
                _lastMouse = e.Location;
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (_mouseDown)
            {
                int totalDx = Math.Abs(e.X - _downPos.X);
                int totalDy = Math.Abs(e.Y - _downPos.Y);
                if (totalDx + totalDy > 15) _dragging = true;

                if (_dragging)
                {
                    _camYaw -= (e.X - _lastMouse.X) * 0.01f;
                    _camPitch += (e.Y - _lastMouse.Y) * 0.01f;
                    if (_camPitch < 0.15f) _camPitch = 0.15f;
                    if (_camPitch > 1.30f) _camPitch = 1.30f;
                    _lastMouse = e.Location;
                }
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (_mouseDown && e.Button == _downButton && !_dragging)
            {
                if (e.Button == MouseButtons.Left) BreakBlockAt(e.Location);
                else if (e.Button == MouseButtons.Right) PlaceBlockAt(e.Location);
            }
            _mouseDown = false;
            _dragging = false;
            _downButton = MouseButtons.None;
            base.OnMouseUp(e);
        }

        private void GetCameraBasis(out Vec3 camPos, out Vec3 target, out Vec3 right, out Vec3 up, out Vec3 forward)
        {
            target = new Vec3(_duckPos.X, _duckPos.Y + DuckHeight * 0.65f, _duckPos.Z);
            camPos=new Vec3(
            target.X - (float)(Math.Sin(_camYaw) * Math.Cos(_camPitch) * _camDist),
            target.Y + (float)(Math.Sin(_camPitch) * _camDist),
            target.Z - (float)(Math.Cos(_camYaw) * Math.Cos(_camPitch) * _camDist)
            );

            float fx = target.X - camPos.X, fy = target.Y - camPos.Y, fz = target.Z - camPos.Z;
            float fl = (float)Math.Sqrt(fx * fx + fy * fy + fz * fz);
            if (fl < 0.0001f) fl = 1f;
            forward = new Vec3(fx / fl, fy / fl, fz / fl);

            float rx = forward.Z, rz = -forward.X;
            float rl = (float)Math.Sqrt(rx * rx + rz * rz);
            if (rl < 0.0001f) rl = 1f;
            right = new Vec3(rx / rl, 0f, rz / rl);

            up = new Vec3(
            right.Z * forward.Y,
            right.X * forward.Z - right.Z * forward.X,
            -right.X * forward.Y
            );
        }

        private Vec3 ScreenToRayDir(Point clientPt, Vec3 right, Vec3 up, Vec3 forward)
        {
            if (ClientSize.Width <= 0 || ClientSize.Height <= 0) return forward;
            float px = (clientPt.X / (float)ClientSize.Width) * RenderW;
            float py = (clientPt.Y / (float)ClientSize.Height) * RenderH;

            float vx = (px - RenderW * 0.5f) / FovScale;
            float vy = (RenderH * 0.5f - py) / FovScale;

            float dx = right.X * vx + up.X * vy + forward.X;
            float dy = right.Y * vx + up.Y * vy + forward.Y;
            float dz = right.Z * vx + up.Z * vy + forward.Z;
            float len = (float)Math.Sqrt(dx * dx + dy * dy + dz * dz);
            if (len < 0.0001f) return forward;
            return new Vec3(dx / len, dy / len, dz / len);
        }

        private bool RaycastWorld(Point clientPt, out int hitIndex, out Vec3 hitNormal)
        {
            hitIndex = -1;
            hitNormal = new Vec3(0f, 1f, 0f);

            Vec3 camPos, target, right, up, forward;
            GetCameraBasis(out camPos, out target, out right, out up, out forward);
            Vec3 dir = ScreenToRayDir(clientPt, right, up, forward);

            float bestT = 1e9f;
            for (int i = 0; i < _world.Count; i++)
            {
                Box3 b = _world[i];
                float t;
                Vec3 n;
                if (IntersectRayBox(camPos, dir, b, out t, out n) && t > 0.1f && t < bestT)
                {
                    bestT = t;
                    hitIndex = i;
                    hitNormal = n;
                }
            }
            return hitIndex >= 0;
        }

        private static bool IntersectRayBox(Vec3 o, Vec3 d, Box3 b, out float tEnter, out Vec3 normal)
        {
            tEnter = 0f;
            normal = new Vec3(0f, 1f, 0f);

            float tmin = -1e9f, tmax = 1e9f;
            Vec3 nmin = new Vec3(0f, 0f, 0f);

            if (Math.Abs(d.X) < 1e-6f) { if (o.X < b.MinX || o.X > b.MaxX) return false; }
            else
            {
                float t1 = (b.MinX - o.X) / d.X, t2 = (b.MaxX - o.X) / d.X;
                Vec3 n1 = new Vec3(-1f, 0f, 0f), n2 = new Vec3(1f, 0f, 0f);
                if (t1 > t2) { float tmp = t1; t1 = t2; t2 = tmp; Vec3 nt = n1; n1 = n2; n2 = nt; }
                if (t1 > tmin) { tmin = t1; nmin = n1; }
                if (t2 < tmax) tmax = t2;
                if (tmin > tmax) return false;
            }

            if (Math.Abs(d.Y) < 1e-6f) { if (o.Y < b.MinY || o.Y > b.MaxY) return false; }
            else
            {
                float t1 = (b.MinY - o.Y) / d.Y, t2 = (b.MaxY - o.Y) / d.Y;
                Vec3 n1 = new Vec3(0f, -1f, 0f), n2 = new Vec3(0f, 1f, 0f);
                if (t1 > t2) { float tmp = t1; t1 = t2; t2 = tmp; Vec3 nt = n1; n1 = n2; n2 = nt; }
                if (t1 > tmin) { tmin = t1; nmin = n1; }
                if (t2 < tmax) tmax = t2;
                if (tmin > tmax) return false;
            }

            if (Math.Abs(d.Z) < 1e-6f) { if (o.Z < b.MinZ || o.Z > b.MaxZ) return false; }
            else
            {
                float t1 = (b.MinZ - o.Z) / d.Z, t2 = (b.MaxZ - o.Z) / d.Z;
                Vec3 n1 = new Vec3(0f, 0f, -1f), n2 = new Vec3(0f, 0f, 1f);
                if (t1 > t2) { float tmp = t1; t1 = t2; t2 = tmp; Vec3 nt = n1; n1 = n2; n2 = nt; }
                if (t1 > tmin) { tmin = t1; nmin = n1; }
                if (t2 < tmax) tmax = t2;
                if (tmin > tmax) return false;
            }

            if (tmax < 0f) return false;
            tEnter = tmin > 0f ? tmin : tmax;
            normal = nmin;
            return true;
        }

        private void BreakBlockAt(Point pt)
        {
            int idx;
            Vec3 n;
            if (!RaycastWorld(pt, out idx, out n)) return;

            Box3 b = _world[idx];
            if (b.MaxY <= 0.51f) return; // Mantieni pavimento base
            _world.RemoveAt(idx);
        }

        private void PlaceBlockAt(Point pt)
        {
            int idx;
            Vec3 n;
            if (!RaycastWorld(pt, out idx, out n)) return;

            Box3 b = _world[idx];
            float cx = (b.MinX + b.MaxX) * 0.5f + n.X;
            float cy = (b.MinY + b.MaxY) * 0.5f + n.Y;
            float cz = (b.MinZ + b.MaxZ) * 0.5f + n.Z;

            Box3 nb = new Box3(cx - 0.5f, cy - 0.5f, cz - 0.5f, cx + 0.5f, cy + 0.5f, cz + 0.5f, Color.FromArgb(245, 224, 92));

            // Evita di piazzare il cubo dentro l'anatroccolo
            bool overlapsDuck =
                _duckPos.X + 0.35f > nb.MinX && _duckPos.X - 0.35f < nb.MaxX &&
                _duckPos.Z + 0.35f > nb.MinZ && _duckPos.Z - 0.35f < nb.MaxZ &&
                _duckPos.Y + DuckHeight > nb.MinY && _duckPos.Y < nb.MaxY;
            if (overlapsDuck) return;

            for (int i = 0; i < _world.Count; i++)
            {
                Box3 ex = _world[i];
                if (Math.Abs((ex.MinX + ex.MaxX) * 0.5f - cx) < 0.1f &&
                    Math.Abs((ex.MinY + ex.MaxY) * 0.5f - cy) < 0.1f &&
                    Math.Abs((ex.MinZ + ex.MaxZ) * 0.5f - cz) < 0.1f)
                    return;
            }

            _world.Add(nb);
        }

        private void OnTick(object sender, EventArgs e)
        {
            DateTime now = DateTime.UtcNow;
            float dt = (float)(now - _lastTick).TotalSeconds;
            _lastTick = now;
            if (dt > 0.05f) dt = 0.05f;

            UpdateMovement(dt);
            RenderScene();
            Invalidate();
        }

        private void UpdateMovement(float dt)
        {
            if (_keys.Contains(Keys.Left)) _camYaw -= 2.0f * dt;
            if (_keys.Contains(Keys.Right)) _camYaw += 2.0f * dt;

            float fx = (float)Math.Sin(_camYaw);
            float fz = (float)Math.Cos(_camYaw);
            float rx = (float)Math.Cos(_camYaw);
            float rz = -(float)Math.Sin(_camYaw);

            float mx = 0f, mz = 0f;
            if (_keys.Contains(Keys.W)) { mx += fx; mz += fz; }
            if (_keys.Contains(Keys.S)) { mx -= fx; mz -= fz; }
            if (_keys.Contains(Keys.D)) { mx += rx; mz += rz; }
            if (_keys.Contains(Keys.A)) { mx -= rx; mz -= rz; }

            float len = (float)Math.Sqrt(mx * mx + mz * mz);
            if (len > 0.001f)
            {
                mx /= len; mz /= len;
                _duckPos.X += mx * 5.0f * dt;
                _duckPos.Z += mz * 5.0f * dt;
                _duckYaw = (float)Math.Atan2(mx, mz);
                _walkPhase += dt * 13f;
            }
            else
            {
                _walkPhase = 0f;
            }

            if (_keys.Contains(Keys.Space) && _grounded)
            {
                _duckVelY = 7.6f;
                _grounded = false;
            }

            _duckVelY -= 19.0f * dt;
            _duckPos.Y += _duckVelY * dt;

            float floorY = GetFloorY(_duckPos.X, _duckPos.Z, _duckPos.Y);
            if (_duckPos.Y <= floorY)
            {
                _duckPos.Y = floorY;
                _duckVelY = 0f;
                _grounded = true;
            }
            else
            {
                _grounded = false;
            }
        }

        private float GetFloorY(float x, float z, float currentY)
        {
            float best = 0.5f;
            for (int i = 0; i < _world.Count; i++)
            {
                Box3 b = _world[i];
                if (x >= b.MinX - 0.35f && x <= b.MaxX + 0.35f &&
                    z >= b.MinZ - 0.35f && z <= b.MaxZ + 0.35f)
                {
                    if (b.MaxY <= currentY + 0.25f && b.MaxY > best)
                    {
                        best = b.MaxY;
                    }
                }
            }
            return best;
        }

        private void RenderScene()
        {
            using (Graphics g = Graphics.FromImage(_fb))
            {
                g.Clear(Color.FromArgb(128, 198, 255));

                Vec3 camPos, target, right, up, forward;
                GetCameraBasis(out camPos, out target, out right, out up, out forward);

                List<RenderQuad> quads = new List<RenderQuad>(1024);

                for (int i = 0; i < _world.Count; i++)
                {
                    AppendBox(quads, _world[i], camPos, right, up, forward);
                }

                AppendDuck(quads, camPos, right, up, forward);

                quads.Sort(delegate(RenderQuad a, RenderQuad b) { return b.Depth.CompareTo(a.Depth); });
                _lastQuadCount = quads.Count;

                for (int i = 0; i < quads.Count; i++)
                {
                    using (SolidBrush br = new SolidBrush(quads[i].Color))
                    {
                        g.FillPolygon(br, quads[i].Pts);
                    }
                }
            }
        }

        private void AppendDuck(List<RenderQuad> quads, Vec3 camPos, Vec3 right, Vec3 up, Vec3 forward)
        {
            float s = DuckHeight / 1.52f;
            float bob = (float)Math.Abs(Math.Sin(_walkPhase)) * 0.06f * s;
            float wing = (float)Math.Sin(_walkPhase) * 0.11f * s;
            Color y = Color.FromArgb(255, 235, 30);
            Color o = Color.FromArgb(255, 130, 15);
            Color b = Color.FromArgb(20, 20, 24);

            AppendBox(quads, MakeDuckPart(-0.45f * s, (0.25f + bob) * s, -0.40f * s, 0.45f * s, (0.90f + bob) * s, 0.40f * s, y), camPos, right, up, forward);
            AppendBox(quads, MakeDuckPart(-0.36f * s, (0.88f + bob) * s, -0.32f * s, 0.36f * s, (1.52f + bob) * s, 0.36f * s, y), camPos, right, up, forward);
            AppendBox(quads, MakeDuckPart(-0.20f * s, (1.05f + bob) * s, 0.34f * s, 0.20f * s, (1.26f + bob) * s, 0.64f * s, o), camPos, right, up, forward);
            AppendBox(quads, MakeDuckPart(-0.39f * s, (1.22f + bob) * s, 0.08f * s, -0.33f * s, (1.36f + bob) * s, 0.24f * s, b), camPos, right, up, forward);
            AppendBox(quads, MakeDuckPart(0.33f * s, (1.22f + bob) * s, 0.08f * s, 0.39f * s, (1.36f + bob) * s, 0.24f * s, b), camPos, right, up, forward);
            AppendBox(quads, MakeDuckPart(-0.62f * s, (0.40f + bob + wing) * s, -0.24f * s, -0.44f * s, (0.80f + bob + wing) * s, 0.24f * s, y), camPos, right, up, forward);
            AppendBox(quads, MakeDuckPart(0.44f * s, (0.40f + bob - wing) * s, -0.24f * s, 0.62f * s, (0.80f + bob - wing) * s, 0.24f * s, y), camPos, right, up, forward);
            AppendBox(quads, MakeDuckPart(-0.30f * s, 0.0f, -0.12f * s, -0.10f * s, 0.28f * s, 0.12f * s, o), camPos, right, up, forward);
            AppendBox(quads, MakeDuckPart(0.10f * s, 0.0f, -0.12f * s, 0.30f * s, 0.28f * s, 0.12f * s, o), camPos, right, up, forward);
        }

        private Box3 MakeDuckPart(float x0, float y0, float z0, float x1, float y1, float z1, Color c)
        {
            float cx = (x0 + x1) * 0.5f;
            float cz = (z0 + z1) * 0.5f;
            float rx = (x1 - x0) * 0.5f;
            float rz = (z1 - z0) * 0.5f;

            float cos = (float)Math.Cos(_duckYaw);
            float sin = (float)Math.Sin(_duckYaw);
            float wx = _duckPos.X + cx * cos + cz * sin;
            float wz = _duckPos.Z - cx * sin + cz * cos;

            return new Box3(wx - rx, _duckPos.Y + y0, wz - rz, wx + rx, _duckPos.Y + y1, wz + rz, c);
        }

        private void AppendBox(List<RenderQuad> quads, Box3 b, Vec3 camPos, Vec3 right, Vec3 up, Vec3 forward)
        {
            Vec3[] c = new Vec3[8];
            c[0] = new Vec3(b.MinX, b.MinY, b.MinZ);
            c[1] = new Vec3(b.MaxX, b.MinY, b.MinZ);
            c[2] = new Vec3(b.MaxX, b.MaxY, b.MinZ);
            c[3] = new Vec3(b.MinX, b.MaxY, b.MinZ);
            c[4] = new Vec3(b.MinX, b.MinY, b.MaxZ);
            c[5] = new Vec3(b.MaxX, b.MinY, b.MaxZ);
            c[6] = new Vec3(b.MaxX, b.MaxY, b.MaxZ);
            c[7] = new Vec3(b.MinX, b.MaxY, b.MaxZ);

            int[,] faces = new int[,]
            {
                { 4, 5, 6, 7 },
                { 1, 0, 3, 2 },
                { 5, 1, 2, 6 },
                { 0, 4, 7, 3 },
                { 3, 2, 6, 7 },
                { 0, 1, 5, 4 }
            };

            Color[] cols = new Color[] { b.SideColor, b.SideColor, b.Color, b.SideColor, b.TopColor, b.SideColor };

            for (int f = 0; f < 6; f++)
            {
                PointF p0, p1, p2, p3;
                float d0, d1, d2, d3;
                if (!Project(c[faces[f, 0]], camPos, right, up, forward, out p0, out d0) ||
                    !Project(c[faces[f, 1]], camPos, right, up, forward, out p1, out d1) ||
                    !Project(c[faces[f, 2]], camPos, right, up, forward, out p2, out d2) ||
                    !Project(c[faces[f, 3]], camPos, right, up, forward, out p3, out d3))
                    continue;

                RenderQuad q = new RenderQuad();
                q.Pts = new PointF[] { p0, p1, p2, p3 };
                q.Depth = (d0 + d1 + d2 + d3) * 0.25f;
                Color baseCol = cols[f];
                float fogStart = 32f, fogEnd = 70f;
                float t = (q.Depth - fogStart) / (fogEnd - fogStart);
                if (t < 0f) t = 0f; else if (t > 1f) t = 1f;
                int skyR = 120, skyG = 180, skyB = 240;
                q.Color = Color.FromArgb(
                (int)(baseCol.R + (skyR - baseCol.R) * t),
                (int)(baseCol.G + (skyG - baseCol.G) * t),
                (int)(baseCol.B + (skyB - baseCol.B) * t)
                );

                quads.Add(q);
            }
        }

        private static bool Project(Vec3 w, Vec3 cam, Vec3 right, Vec3 up, Vec3 forward, out PointF pt, out float zDist)
        {
            pt = PointF.Empty;
            zDist = 0f;

            float dx = w.X - cam.X, dy = w.Y - cam.Y, dz = w.Z - cam.Z;
            float vx = dx * right.X + dy * right.Y + dz * right.Z;
            float vy = dx * up.X + dy * up.Y + dz * up.Z;
            float vz = dx * forward.X + dy * forward.Y + dz * forward.Z;

            if (vz <= 0.2f) return false;

            float scale = FovScale / vz;
            pt = new PointF(RenderW * 0.5f + vx * scale, RenderH * 0.5f - vy * scale);
            zDist = vz;
            return true;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(_fb, 0, 0, ClientSize.Width, ClientSize.Height);
            DateTime now = DateTime.UtcNow;
            double dt = (now - _lastTick).TotalSeconds;
            if (dt < 0.0) dt = 0.0;
            _lastTick = now;

            _fpsFrames++;
            _fpsTimer += dt;
            if (_fpsTimer >= 0.5)
            {
            _currentFps = (float)(_fpsFrames / _fpsTimer);
            _fpsFrames = 0;
            _fpsTimer = 0.0;
            }


            string hud = string.Format(
                CultureInfo.InvariantCulture,
                "X: {0:0.00}   Y: {1:0.00}   Z: {2:0.00}   Quads: {3}   FPS: {4:0}   GND: {5}\nWASD: Muovi  SPAZIO: Salta  Drag: Camera  LMB: Rompi  RMB: Piazza",
                _duckPos.X, _duckPos.Y, _duckPos.Z, _lastQuadCount, _currentFps, _grounded ? "1" : "0"
            );

            using (SolidBrush bg = new SolidBrush(Color.FromArgb(190, 16, 20, 28)))
            using (SolidBrush fg = new SolidBrush(Color.FromArgb(255, 248, 224)))
            using (Font font = new Font("Consolas", 11f, FontStyle.Bold))
            {
                g.FillRectangle(bg, 12, 12, 595, 56);
                g.DrawString(hud, font, fg, 20, 18);
            }
        }
    }

    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new GameForm());
        }
    }
}