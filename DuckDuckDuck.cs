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
        private const float DuckHeight = 1.00f; // Esattamente 1 blocco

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

        private bool _dragging = false;
        private Point _lastMouse;
        private DateTime _lastTick;
        private int _lastQuadCount = 0;

        public GameForm()
        {
            Text = "8-Bit Duck Voxel Game (1 Block Tall)";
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

            // Blocchi di riferimento (altezza 1 e 2 blocchi)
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
                _dragging = true;
                _lastMouse = e.Location;
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (_dragging)
            {
                _camYaw -= (e.X - _lastMouse.X) * 0.01f;
                _camPitch += (e.Y - _lastMouse.Y) * 0.01f;
                if (_camPitch < 0.15f) _camPitch = 0.15f;
                if (_camPitch > 1.30f) _camPitch = 1.30f;
                _lastMouse = e.Location;
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseUp(MouseEventArgs e) { _dragging = false; base.OnMouseUp(e); }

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

                Vec3 target = new Vec3(_duckPos.X, _duckPos.Y + DuckHeight * 0.65f, _duckPos.Z);
                Vec3 camPos = new Vec3(
                    target.X - (float)(Math.Sin(_camYaw) * Math.Cos(_camPitch) * _camDist),
                    target.Y + (float)(Math.Sin(_camPitch) * _camDist),
                    target.Z - (float)(Math.Cos(_camYaw) * Math.Cos(_camPitch) * _camDist)
                );

                List<RenderQuad> quads = new List<RenderQuad>(1024);

                for (int i = 0; i < _world.Count; i++)
                {
                    AppendBox(quads, _world[i], camPos, target);
                }

                AppendDuck(quads, camPos, target);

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

        private void AppendDuck(List<RenderQuad> quads, Vec3 camPos, Vec3 target)
        {
            float s = DuckHeight / 1.52f; // Scala esatta affinché la testa arrivi a 1.00 blocco
            float bob = (float)Math.Abs(Math.Sin(_walkPhase)) * 0.06f * s;
            float wing = (float)Math.Sin(_walkPhase) * 0.11f * s;
            Color y = Color.FromArgb(255, 235, 30);
            Color o = Color.FromArgb(255, 130, 15);
            Color b = Color.FromArgb(20, 20, 24);

            // Corpo
            AppendBox(quads, MakeDuckPart(-0.45f * s, (0.25f + bob) * s, -0.40f * s, 0.45f * s, (0.90f + bob) * s, 0.40f * s, y), camPos, target);
            // Testa (cima a 1.52 * s = 1.00 blocco)
            AppendBox(quads, MakeDuckPart(-0.36f * s, (0.88f + bob) * s, -0.32f * s, 0.36f * s, (1.52f + bob) * s, 0.36f * s, y), camPos, target);
            // Becco
            AppendBox(quads, MakeDuckPart(-0.20f * s, (1.05f + bob) * s, 0.34f * s, 0.20f * s, (1.26f + bob) * s, 0.64f * s, o), camPos, target);
            // Occhi
            AppendBox(quads, MakeDuckPart(-0.39f * s, (1.22f + bob) * s, 0.08f * s, -0.33f * s, (1.36f + bob) * s, 0.24f * s, b), camPos, target);
            AppendBox(quads, MakeDuckPart(0.33f * s, (1.22f + bob) * s, 0.08f * s, 0.39f * s, (1.36f + bob) * s, 0.24f * s, b), camPos, target);
            // Ali
            AppendBox(quads, MakeDuckPart(-0.62f * s, (0.40f + bob + wing) * s, -0.24f * s, -0.44f * s, (0.80f + bob + wing) * s, 0.24f * s, y), camPos, target);
            AppendBox(quads, MakeDuckPart(0.44f * s, (0.40f + bob - wing) * s, -0.24f * s, 0.62f * s, (0.80f + bob - wing) * s, 0.24f * s, y), camPos, target);
            // Zampe
            AppendBox(quads, MakeDuckPart(-0.30f * s, 0.0f, -0.12f * s, -0.10f * s, 0.28f * s, 0.12f * s, o), camPos, target);
            AppendBox(quads, MakeDuckPart(0.10f * s, 0.0f, -0.12f * s, 0.30f * s, 0.28f * s, 0.12f * s, o), camPos, target);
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

        private void AppendBox(List<RenderQuad> quads, Box3 b, Vec3 camPos, Vec3 target)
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
                if (!Project(c[faces[f, 0]], camPos, target, out p0, out d0) ||
                    !Project(c[faces[f, 1]], camPos, target, out p1, out d1) ||
                    !Project(c[faces[f, 2]], camPos, target, out p2, out d2) ||
                    !Project(c[faces[f, 3]], camPos, target, out p3, out d3))
                    continue;

                RenderQuad q = new RenderQuad();
                q.Pts = new PointF[] { p0, p1, p2, p3 };
                q.Depth = (d0 + d1 + d2 + d3) * 0.25f;
                q.Color = cols[f];
                quads.Add(q);
            }
        }

        private static bool Project(Vec3 w, Vec3 cam, Vec3 tgt, out PointF pt, out float zDist)
        {
            pt = PointF.Empty;
            zDist = 0f;

            float fx = tgt.X - cam.X, fy = tgt.Y - cam.Y, fz = tgt.Z - cam.Z;
            float fl = (float)Math.Sqrt(fx * fx + fy * fy + fz * fz);
            if (fl < 0.0001f) return false;
            fx /= fl; fy /= fl; fz /= fl;

            float rx = fz, ry = 0f, rz = -fx;
            float rl = (float)Math.Sqrt(rx * rx + rz * rz);
            if (rl < 0.0001f) return false;
            rx /= rl; rz /= rl;

            float ux = ry * fz - rz * fy;
            float uy = rz * fx - rx * fz;
            float uz = rx * fy - ry * fx;

            float dx = w.X - cam.X, dy = w.Y - cam.Y, dz = w.Z - cam.Z;
            float vx = dx * rx + dy * ry + dz * rz;
            float vy = dx * ux + dy * uy + dz * uz;
            float vz = dx * fx + dy * fy + dz * fz;

            if (vz <= 0.2f) return false;

            float scale = 165f / vz;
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

            string hud = string.Format(
                CultureInfo.InvariantCulture,
                "X: {0:0.00}   Y: {1:0.00}   Z: {2:0.00}   Quads: {3}   GND: {4}\nWASD: Muovi   SPAZIO: Salta   Mouse/Frecce: Camera",
                _duckPos.X, _duckPos.Y, _duckPos.Z, _lastQuadCount, _grounded ? "1" : "0"
            );

            using (SolidBrush bg = new SolidBrush(Color.FromArgb(190, 16, 20, 28)))
            using (SolidBrush fg = new SolidBrush(Color.FromArgb(255, 248, 224)))
            using (Font font = new Font("Consolas", 11f, FontStyle.Bold))
            {
                g.FillRectangle(bg, 12, 12, 520, 56);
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