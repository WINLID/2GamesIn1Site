using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

class PaperottoCraft : Form {
    // --- API WINDOWS PER EFFETTO VETRO SFOCATO (AERO BLUR) ---
    [StructLayout(LayoutKind.Sequential)]
    struct WindowCompositionAttributeData {
        public int Attribute;
        public IntPtr Data;
        public int SizeOfData;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct AccentPolicy {
        public int AccentState;
        public int AccentFlags;
        public int GradientColor;
        public int AnimationId;
    }

    [DllImport("user32.dll")]
    static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionAttributeData data);

    [DllImport("user32.dll")]
    static extern bool ReleaseCapture();

    [DllImport("user32.dll")]
    static extern IntPtr SendMessage(IntPtr hWnd, int Msg, int wParam, int lParam);

    const int TITLE_H = 30;
    const int BORDER_W = 6;
    int hoveredBtn = 0; // 0=nessuno, 1=minimizza, 2=ingrandisci, 3=chiudi
    Bitmap appIconBmp;

    protected override void OnHandleCreated(EventArgs e) {
        base.OnHandleCreated(e);
        EnableAeroGlass();
    }

    void EnableAeroGlass() {
        try {
            AccentPolicy accent = new AccentPolicy();
            accent.AccentState = 3; // ACCENT_ENABLE_BLURBEHIND (vetro sfocato stile Aero)
            int size = Marshal.SizeOf(accent);
            IntPtr ptr = Marshal.AllocHGlobal(size);
            Marshal.StructureToPtr(accent, ptr, false);

            WindowCompositionAttributeData data = new WindowCompositionAttributeData();
            data.Attribute = 19; // WCA_ACCENT_POLICY
            data.SizeOfData = size;
            data.Data = ptr;

            SetWindowCompositionAttribute(this.Handle, ref data);
            Marshal.FreeHGlobal(ptr);
        } catch { }
    }

    int GameWidth { get { return this.ClientSize.Width - BORDER_W * 2; } }
    int GameHeight { get { return this.ClientSize.Height - TITLE_H - BORDER_W; } }

    // --- VARIABILI DI GIOCO (INVARIATE) ---
    const int WORLD_W = 160;
    const int WORLD_H = 64;
    const int TILE = 32;

    // Tipi di blocco:
    // 0=Aria, 1=Erba, 2=Terra, 3=Pietra, 4=Legno, 5=Foglie, 6=Mattoni, 7=Vetro, 8=Torcia, 9=TNT, 10=Acqua, 11=Oro
    byte[,] world = new byte[WORLD_W, WORLD_H];
    int[] hotbarTypes = new int[] { 1, 2, 3, 4, 5, 6, 7, 8, 9 };
    string[] blockNames = new string[] {
        "Aria", "Erba", "Terra", "Pietra", "Legno", "Foglie",
        "Mattoni", "Vetro", "Torcia", "TNT", "Acqua", "Oro"
    };
    int[] inventory = new int[12];
    int selectedSlot = 0;

    // Stato Paperotto
    float px, py, vx, vy;
    float pw = 22f, ph = 26f;
    bool onGround = false;
    bool facingRight = true;
    float walkAnim = 0f;

    // Input & Mondo
    bool keyLeft, keyRight, keyJump;
    Point mousePos;
    int hoverX = -1, hoverY = -1;
    bool inReach = false;
    float dayTime = 0.25f;
    Random rng = new Random();

    class Particle {
        public float x, y, vx, vy;
        public Color col;
        public int life;
    }
    class ActiveTnt {
        public int gx, gy, timer;
    }
    List<Particle> particles = new List<Particle>();
    List<ActiveTnt> tnts = new List<ActiveTnt>();
    Timer gameTimer;

    public PaperottoCraft() {
        this.Text = "PaperottoCraft - Windows 7 Ultimate Edition";
        this.FormBorderStyle = FormBorderStyle.None;
        this.ClientSize = new Size(960 + BORDER_W * 2, 600 + TITLE_H + BORDER_W);
        this.StartPosition = FormStartPosition.CenterScreen;
        this.BackColor = Color.Black;
        this.DoubleBuffered = true;
        this.SetStyle(
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.UserPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.SupportsTransparentBackColor,
            true
        );

        appIconBmp = SystemIcons.Application.ToBitmap();

        GenerateWorld();

        for (int i = 1; i <= 9; i++) inventory[i] = 32;
        inventory[9] = 10;

        gameTimer = new Timer();
        gameTimer.Interval = 16;
        gameTimer.Tick += GameLoop;
        gameTimer.Start();
    }

    void GenerateWorld() {
        double seed1 = rng.NextDouble() * 100;
        double seed2 = rng.NextDouble() * 100;
        int waterLevel = 32;

        for (int x = 0; x < WORLD_W; x++) {
            double n = Math.Sin(x * 0.08 + seed1) * 5.0 + Math.Cos(x * 0.19 + seed2) * 2.5;
            int surfaceY = 28 + (int)Math.Round(n);

            for (int y = 0; y < WORLD_H; y++) {
                if (y < surfaceY) {
                    if (y >= waterLevel) world[x, y] = 10;
                    else world[x, y] = 0;
                } else if (y == surfaceY) {
                    world[x, y] = (y >= waterLevel) ? (byte)2 : (byte)1;
                } else if (y < surfaceY + 4) {
                    world[x, y] = 2;
                } else {
                    double cave = Math.Sin(x * 0.25 + seed2) * Math.Cos(y * 0.28 + seed1);
                    if (cave > 0.68 && y > surfaceY + 6 && y < WORLD_H - 3) {
                        world[x, y] = 0;
                    } else if (y > surfaceY + 8 && rng.Next(100) < 4) {
                        world[x, y] = 11;
                    } else {
                        world[x, y] = 3;
                    }
                }
            }

            if (x > 5 && x < WORLD_W - 5 && surfaceY < waterLevel - 1 && rng.Next(100) < 13) {
                int trunkH = rng.Next(3, 6);
                for (int ty = 1; ty <= trunkH; ty++) {
                    if (surfaceY - ty > 2) world[x, surfaceY - ty] = 4;
                }
                int topY = surfaceY - trunkH;
                for (int lx = x - 2; lx <= x + 2; lx++) {
                    for (int ly = topY - 2; ly <= topY; ly++) {
                        if (lx >= 0 && lx < WORLD_W && ly >= 0 && world[lx, ly] == 0) {
                            if (Math.Abs(lx - x) == 2 && ly == topY - 2) continue;
                            world[lx, ly] = 5;
                        }
                    }
                }
                x += 3;
            }
        }

        int spawnX = WORLD_W / 2;
        int spawnY = 5;
        while (spawnY < WORLD_H - 2 && (world[spawnX, spawnY] == 0 || world[spawnX, spawnY] == 10)) {
            spawnY++;
        }
        px = spawnX * TILE + 4;
        py = (spawnY - 1) * TILE - ph;
    }

    bool IsSolid(int gx, int gy) {
        if (gx < 0 || gx >= WORLD_W || gy < 0 || gy >= WORLD_H) return true;
        byte b = world[gx, gy];
        return b != 0 && b != 8 && b != 10;
    }

    bool IsInWater() {
        int gx = (int)((px + pw / 2) / TILE);
        int gy = (int)((py + ph / 2) / TILE);
        if (gx < 0 || gx >= WORLD_W || gy < 0 || gy >= WORLD_H) return false;
        return world[gx, gy] == 10;
    }

    void GameLoop(object sender, EventArgs e) {
        dayTime += 0.00018f;
        if (dayTime > 1f) dayTime -= 1f;

        bool swimming = IsInWater();
        float speed = swimming ? 2.4f : 4.2f;

        if (keyLeft) { vx = -speed; facingRight = false; walkAnim += 0.25f; }
        else if (keyRight) { vx = speed; facingRight = true; walkAnim += 0.25f; }
        else { vx *= 0.7f; if (Math.Abs(vx) < 0.1f) vx = 0; walkAnim = 0; }

        if (swimming) {
            vy += 0.18f;
            if (vy > 2.2f) vy = 2.2f;
            if (keyJump) vy = -3.2f;
        } else {
            vy += 0.55f;
            if (vy > 13f) vy = 13f;
            if (keyJump && onGround) {
                vy = -9.6f;
                onGround = false;
            }
        }

        px += vx;
        if (CheckCollision(px, py)) {
            while (CheckCollision(px, py)) px -= Math.Sign(vx) * 0.5f;
            vx = 0;
        }

                // Movimento Y + collisioni
        onGround = false;
        py += vy;
        if (CheckCollision(px, py)) {
            if (vy > 0) {
                onGround = true;
                int bottomTile = (int)Math.Floor((py + ph - 0.1f) / TILE);
                py = bottomTile * TILE - ph;
            } else if (vy < 0) {
                int topTile = (int)Math.Floor(py / TILE);
                py = (topTile + 1) * TILE;
            }
            vy = 0;
        }

        for (int i = tnts.Count - 1; i >= 0; i--) {
            tnts[i].timer--;
            if (tnts[i].timer <= 0) {
                Explode(tnts[i].gx, tnts[i].gy);
                tnts.RemoveAt(i);
            }
        }

        for (int i = particles.Count - 1; i >= 0; i--) {
            particles[i].x += particles[i].vx;
            particles[i].y += particles[i].vy;
            particles[i].vy += 0.25f;
            particles[i].life--;
            if (particles[i].life <= 0) particles.RemoveAt(i);
        }

        UpdateHover();
        this.Invalidate();
    }

    bool CheckCollision(float nx, float ny) {
        int left = (int)Math.Floor(nx / TILE);
        int right = (int)Math.Floor((nx + pw - 0.1f) / TILE);
        int top = (int)Math.Floor(ny / TILE);
        int bottom = (int)Math.Floor((ny + ph - 0.1f) / TILE);

        for (int gx = left; gx <= right; gx++) {
            for (int gy = top; gy <= bottom; gy++) {
                if (IsSolid(gx, gy)) return true;
            }
        }
        return false;
    }

    void GetCamera(out float camX, out float camY) {
        camX = px + pw / 2 - GameWidth / 2;
        camY = py + ph / 2 - GameHeight / 2;
        if (camX < 0) camX = 0;
        if (camY < 0) camY = 0;
        float maxX = WORLD_W * TILE - GameWidth;
        float maxY = WORLD_H * TILE - GameHeight;
        if (camX > maxX) camX = maxX;
        if (camY > maxY) camY = maxY;
    }

    void UpdateHover() {
        float camX, camY;
        GetCamera(out camX, out camY);
        hoverX = (int)((mousePos.X + camX) / TILE);
        hoverY = (int)((mousePos.Y + camY) / TILE);

        float dist = (float)Math.Sqrt(
            Math.Pow((hoverX * TILE + TILE / 2) - (px + pw / 2), 2) +
            Math.Pow((hoverY * TILE + TILE / 2) - (py + ph / 2), 2)
        );
        inReach = (hoverX >= 0 && hoverX < WORLD_W && hoverY >= 0 && hoverY < WORLD_H && dist <= TILE * 5.2f);
    }

    void SpawnParticles(int gx, int gy, Color c, int count) {
        for (int i = 0; i < count; i++) {
            Particle p = new Particle();
            p.x = gx * TILE + rng.Next(4, TILE - 4);
            p.y = gy * TILE + rng.Next(4, TILE - 4);
            p.vx = (float)(rng.NextDouble() * 6 - 3);
            p.vy = (float)(rng.NextDouble() * -5 - 1);
            p.col = c;
            p.life = rng.Next(15, 30);
            particles.Add(p);
        }
    }

    void Explode(int cx, int cy) {
        world[cx, cy] = 0;
        int radius = 3;
        for (int x = cx - radius; x <= cx + radius; x++) {
            for (int y = cy - radius; y <= cy + radius; y++) {
                if (x > 0 && x < WORLD_W - 1 && y > 0 && y < WORLD_H - 1) {
                    if ((x - cx) * (x - cx) + (y - cy) * (y - cy) <= radius * radius) {
                        byte b = world[x, y];
                        if (b == 9 && (x != cx || y != cy)) {
                            tnts.Add(new ActiveTnt { gx = x, gy = y, timer = 15 });
                        }
                        if (b != 0) {
                            SpawnParticles(x, y, GetBlockColor(b), 4);
                            world[x, y] = 0;
                        }
                    }
                }
            }
        }
        SpawnParticles(cx, cy, Color.OrangeRed, 25);
    }

    Color GetBlockColor(byte b) {
        switch (b) {
            case 1: return Color.FromArgb(86, 176, 56);
            case 2: return Color.FromArgb(134, 96, 67);
            case 3: return Color.FromArgb(128, 128, 128);
            case 4: return Color.FromArgb(107, 81, 45);
            case 5: return Color.FromArgb(46, 130, 38);
            case 6: return Color.FromArgb(178, 72, 54);
            case 7: return Color.FromArgb(190, 235, 250);
            case 8: return Color.Gold;
            case 9: return Color.FromArgb(215, 45, 45);
            case 10: return Color.FromArgb(160, 40, 120, 235);
            case 11: return Color.FromArgb(245, 205, 45);
            default: return Color.White;
        }
    }

    // --- GESTIONE PULSANTI E TRASCINAMENTO AERO ---
    Rectangle GetMinBtnRect() { return new Rectangle(this.ClientSize.Width - BORDER_W - 102, 1, 28, 20); }
    Rectangle GetMaxBtnRect() { return new Rectangle(this.ClientSize.Width - BORDER_W - 74, 1, 28, 20); }
    Rectangle GetCloseBtnRect() { return new Rectangle(this.ClientSize.Width - BORDER_W - 46, 1, 46, 20); }

    protected override void OnMouseMove(MouseEventArgs e) {
        int prevHover = hoveredBtn;
        if (GetMinBtnRect().Contains(e.Location)) hoveredBtn = 1;
        else if (GetMaxBtnRect().Contains(e.Location)) hoveredBtn = 2;
        else if (GetCloseBtnRect().Contains(e.Location)) hoveredBtn = 3;
        else hoveredBtn = 0;

        if (prevHover != hoveredBtn) this.Invalidate(new Rectangle(0, 0, this.ClientSize.Width, TITLE_H));

        mousePos = new Point(e.X - BORDER_W, e.Y - TITLE_H);
    }

    protected override void OnMouseLeave(EventArgs e) {
        base.OnMouseLeave(e);
        if (hoveredBtn != 0) {
            hoveredBtn = 0;
            this.Invalidate(new Rectangle(0, 0, this.ClientSize.Width, TITLE_H));
        }
    }

    protected override void OnMouseDown(MouseEventArgs e) {
        // Click nella barra del titolo Aero Glass
        if (e.Y < TITLE_H && e.Button == MouseButtons.Left) {
            if (hoveredBtn == 1) { this.WindowState = FormWindowState.Minimized; return; }
            if (hoveredBtn == 2) {
                this.WindowState = (this.WindowState == FormWindowState.Maximized)
                    ? FormWindowState.Normal : FormWindowState.Maximized;
                return;
            }
            if (hoveredBtn == 3) { this.Close(); return; }

            if (e.Clicks == 2) {
                this.WindowState = (this.WindowState == FormWindowState.Maximized)
                    ? FormWindowState.Normal : FormWindowState.Maximized;
                return;
            }

            ReleaseCapture();
            SendMessage(this.Handle, 0xA1, 0x2, 0); // Trascina finestra
            return;
        }

        // Click nell'area di gioco
        mousePos = new Point(e.X - BORDER_W, e.Y - TITLE_H);
        UpdateHover();
        if (!inReach) return;

        if (e.Button == MouseButtons.Left) {
            byte target = world[hoverX, hoverY];
            if (target != 0 && target != 10) {
                if (target == 9) {
                    tnts.Add(new ActiveTnt { gx = hoverX, gy = hoverY, timer = 55 });
                    world[hoverX, hoverY] = 0;
                } else {
                    int drop = (target == 11) ? 8 : target;
                    if (drop <= 9) inventory[drop]++;
                    SpawnParticles(hoverX, hoverY, GetBlockColor(target), 10);
                    world[hoverX, hoverY] = 0;
                }
            }
        } else if (e.Button == MouseButtons.Right) {
            int blockToPlace = hotbarTypes[selectedSlot];
            byte current = world[hoverX, hoverY];
            if ((current == 0 || current == 10) && inventory[blockToPlace] > 0) {
                world[hoverX, hoverY] = (byte)blockToPlace;
                if (CheckCollision(px, py)) {
                    world[hoverX, hoverY] = current;
                } else {
                    inventory[blockToPlace]--;
                }
            }
        }
    }

    protected override void OnMouseWheel(MouseEventArgs e) {
        if (e.Delta > 0) selectedSlot = (selectedSlot + 8) % 9;
        else selectedSlot = (selectedSlot + 1) % 9;
    }

    protected override void OnKeyDown(KeyEventArgs e) {
        if (e.KeyCode == Keys.A || e.KeyCode == Keys.Left) keyLeft = true;
        if (e.KeyCode == Keys.D || e.KeyCode == Keys.Right) keyRight = true;
        if (e.KeyCode == Keys.W || e.KeyCode == Keys.Up || e.KeyCode == Keys.Space) keyJump = true;
        if (e.KeyCode == Keys.T) dayTime = (dayTime + 0.25f) % 1f;

        if (e.KeyCode >= Keys.D1 && e.KeyCode <= Keys.D9) {
            selectedSlot = e.KeyCode - Keys.D1;
        }
    }

    protected override void OnKeyUp(KeyEventArgs e) {
        if (e.KeyCode == Keys.A || e.KeyCode == Keys.Left) keyLeft = false;
        if (e.KeyCode == Keys.D || e.KeyCode == Keys.Right) keyRight = false;
        if (e.KeyCode == Keys.W || e.KeyCode == Keys.Up || e.KeyCode == Keys.Space) keyJump = false;
    }

    // --- DISEGNO INTERFACCIA AERO GLASS + MONDO DI GIOCO ---
    protected override void OnPaint(PaintEventArgs e) {
        Graphics g = e.Graphics;

        // 1. Sfondo trasparente per far passare la sfocatura DWM
        g.Clear(Color.Transparent);
        DrawAeroFrame(g);

        // 2. Sposta l'origine dentro la cornice Aero per disegnare il gioco invariato
        g.SetClip(new Rectangle(BORDER_W, TITLE_H, GameWidth, GameHeight));
        g.TranslateTransform(BORDER_W, TITLE_H);

        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;

        float daylight = (float)Math.Max(0.15, Math.Sin(dayTime * Math.PI));
        Color sky = Color.FromArgb(
            (int)(125 * daylight),
            (int)(195 * daylight),
            (int)(255 * daylight)
        );
        using (SolidBrush skyBrush = new SolidBrush(sky)) {
            g.FillRectangle(skyBrush, 0, 0, GameWidth, GameHeight);
        }

        float camX, camY;
        GetCamera(out camX, out camY);

        int startX = Math.Max(0, (int)(camX / TILE));
        int endX = Math.Min(WORLD_W - 1, (int)((camX + GameWidth) / TILE) + 1);
        int startY = Math.Max(0, (int)(camY / TILE));
        int endY = Math.Min(WORLD_H - 1, (int)((camY + GameHeight) / TILE) + 1);

        for (int x = startX; x <= endX; x++) {
            for (int y = startY; y <= endY; y++) {
                byte b = world[x, y];
                if (b == 0) continue;
                int sx = (int)(x * TILE - camX);
                int sy = (int)(y * TILE - camY);
                DrawBlock(g, b, sx, sy, TILE);
            }
        }

        foreach (ActiveTnt t in tnts) {
            int sx = (int)(t.gx * TILE - camX);
            int sy = (int)(t.gy * TILE - camY);
            if ((t.timer / 5) % 2 == 0) {
                g.FillRectangle(Brushes.White, sx, sy, TILE, TILE);
            } else {
                DrawBlock(g, 9, sx, sy, TILE);
            }
        }

        DrawDuck(g, (int)(px - camX), (int)(py - camY));

        foreach (Particle p in particles) {
            using (SolidBrush br = new SolidBrush(p.col)) {
                g.FillRectangle(br, p.x - camX, p.y - camY, 4, 4);
            }
        }

        if (inReach) {
            int hx = (int)(hoverX * TILE - camX);
            int hy = (int)(hoverY * TILE - camY);
            using (Pen pen = new Pen(Color.FromArgb(220, Color.White), 2)) {
                g.DrawRectangle(pen, hx, hy, TILE, TILE);
            }
        }

        if (daylight < 0.65f) {
            int alpha = (int)((0.65f - daylight) * 230);
            using (SolidBrush nightBrush = new SolidBrush(Color.FromArgb(alpha, 8, 12, 28))) {
                g.FillRectangle(nightBrush, 0, 0, GameWidth, GameHeight);
            }
            for (int x = startX; x <= endX; x++) {
                for (int y = startY; y <= endY; y++) {
                    if (world[x, y] == 8) {
                        int sx = (int)(x * TILE - camX + TILE / 2);
                        int sy = (int)(y * TILE - camY + TILE / 2);
                        using (SolidBrush glow = new SolidBrush(Color.FromArgb(95, 255, 220, 90))) {
                            g.FillEllipse(glow, sx - 75, sy - 75, 150, 150);
                        }
                    }
                }
            }
        }

        DrawHotbar(g);
        g.ResetTransform();
        g.ResetClip();
    }

    void DrawAeroFrame(Graphics g) {
        int w = this.ClientSize.Width;
        int h = this.ClientSize.Height;

        // Tinta azzurra semitrasparente del vetro Windows 7
        using (SolidBrush glassTint = new SolidBrush(Color.FromArgb(95, 115, 175, 235))) {
            g.FillRectangle(glassTint, 0, 0, w, h);
        }

        // Riflessi diagonali bianchi tipici di Windows 7 Aero
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (SolidBrush streak = new SolidBrush(Color.FromArgb(42, 255, 255, 255))) {
            g.FillPolygon(streak, new Point[] {
                new Point(110, 0), new Point(165, 0),
                new Point(135, TITLE_H), new Point(80, TITLE_H)
            });
            g.FillPolygon(streak, new Point[] {
                new Point(180, 0), new Point(200, 0),
                new Point(170, TITLE_H), new Point(150, TITLE_H)
            });
            g.FillPolygon(streak, new Point[] {
                new Point(w - 260, 0), new Point(w - 195, 0),
                new Point(w - 225, TITLE_H), new Point(w - 290, TITLE_H)
            });
        }

        // Riflesso superiore lucido della barra del titolo
        using (LinearGradientBrush topSheen = new LinearGradientBrush(
            new Rectangle(0, 0, w, TITLE_H / 2),
            Color.FromArgb(115, 255, 255, 255),
            Color.FromArgb(15, 255, 255, 255),
            LinearGradientMode.Vertical)) {
            g.FillRectangle(topSheen, 1, 1, w - 2, TITLE_H / 2);
        }

        // Icona classica 16x16
        if (appIconBmp != null) {
            g.DrawImage(appIconBmp, BORDER_W + 2, (TITLE_H - 16) / 2, 16, 16);
        }

        // Titolo con bagliore bianco Aero per leggibilità sul vetro
        using (Font titleFont = new Font("Segoe UI", 9.5f, FontStyle.Regular)) {
            int textX = BORDER_W + 24;
            int textY = 6;
            using (SolidBrush glowBrush = new SolidBrush(Color.FromArgb(130, 255, 255, 255))) {
                for (int dx = -1; dx <= 1; dx++) {
                    for (int dy = -1; dy <= 1; dy++) {
                        if (dx != 0 || dy != 0)
                            g.DrawString(this.Text, titleFont, glowBrush, textX + dx, textY + dy);
                    }
                }
            }
            g.DrawString(this.Text, titleFont, Brushes.Black, textX, textY);
        }

        // Pulsanti finestra Aero Glass (Minimizza, Ingrandisci, Chiudi)
        DrawAeroCaptionButtons(g);

        // Doppio bordo vetro esterno + bordo interno intorno al gioco
        g.SmoothingMode = SmoothingMode.Default;
        using (Pen outerDark = new Pen(Color.FromArgb(180, 40, 65, 95)))
        using (Pen innerLight = new Pen(Color.FromArgb(170, 255, 255, 255))) {
            g.DrawRectangle(outerDark, 0, 0, w - 1, h - 1);
            g.DrawRectangle(innerLight, 1, 1, w - 3, h - 3);
            g.DrawRectangle(innerLight, BORDER_W - 1, TITLE_H - 1, GameWidth + 1, GameHeight + 1);
            g.DrawRectangle(outerDark, BORDER_W - 2, TITLE_H - 2, GameWidth + 3, GameHeight + 3);
        }
    }

    void DrawAeroCaptionButtons(Graphics g) {
        Rectangle rMin = GetMinBtnRect();
        Rectangle rMax = GetMaxBtnRect();
        Rectangle rClose = GetCloseBtnRect();

        // Riduci a icona
        DrawSingleAeroButton(g, rMin, hoveredBtn == 1, false);
        using (Pen p = new Pen(Color.White, 2)) {
            g.DrawLine(p, rMin.X + 9, rMin.Y + 13, rMin.X + 18, rMin.Y + 13);
        }

        // Ingrandisci / Ripristina
        DrawSingleAeroButton(g, rMax, hoveredBtn == 2, false);
        using (Pen p = new Pen(Color.White, 1.5f)) {
            g.DrawRectangle(p, rMax.X + 9, rMax.Y + 5, 9, 8);
            g.DrawLine(p, rMax.X + 9, rMax.Y + 6, rMax.X + 18, rMax.Y + 6);
        }

        // Chiudi (rosso vetro Windows 7)
        DrawSingleAeroButton(g, rClose, hoveredBtn == 3, true);
        using (Pen p = new Pen(Color.White, 2)) {
            int cx = rClose.X + rClose.Width / 2;
            int cy = rClose.Y + rClose.Height / 2;
            g.DrawLine(p, cx - 4, cy - 4, cx + 4, cy + 4);
            g.DrawLine(p, cx + 4, cy - 4, cx - 4, cy + 4);
        }
    }

    void DrawSingleAeroButton(Graphics g, Rectangle r, bool hovered, bool isClose) {
        Color topCol, botCol;
        if (isClose) {
            topCol = hovered ? Color.FromArgb(245, 250, 120, 110) : Color.FromArgb(200, 225, 100, 90);
            botCol = hovered ? Color.FromArgb(245, 210, 35, 25) : Color.FromArgb(200, 175, 45, 35);
        } else {
            topCol = hovered ? Color.FromArgb(215, 130, 200, 255) : Color.FromArgb(95, 255, 255, 255);
            botCol = hovered ? Color.FromArgb(215, 40, 125, 215) : Color.FromArgb(65, 160, 200, 240);
        }

        using (LinearGradientBrush br = new LinearGradientBrush(r, topCol, botCol, LinearGradientMode.Vertical)) {
            g.FillRectangle(br, r);
        }
        using (Pen border = new Pen(Color.FromArgb(180, 45, 70, 100)))
        using (Pen innerGlow = new Pen(Color.FromArgb(140, 255, 255, 255))) {
            g.DrawRectangle(border, r);
            g.DrawLine(innerGlow, r.X + 1, r.Y + 1, r.Right - 1, r.Y + 1);
        }
    }

    void DrawBlock(Graphics g, byte b, int x, int y, int s) {
        using (SolidBrush br = new SolidBrush(GetBlockColor(b))) {
            if (b == 8) {
                g.FillRectangle(Brushes.SaddleBrown, x + s * 3 / 7, y + s / 3, s / 6, s * 2 / 3);
                g.FillRectangle(Brushes.Gold, x + s * 3 / 7 - 1, y + s / 5, s / 6 + 2, s / 5);
                return;
            }
            g.FillRectangle(br, x, y, s, s);
        }

        if (b == 1) {
            using (SolidBrush dirt = new SolidBrush(Color.FromArgb(134, 96, 67))) {
                g.FillRectangle(dirt, x, y + s / 3, s, s - s / 3);
            }
        } else if (b == 6) {
            g.DrawLine(Pens.LightGray, x, y + s / 2, x + s, y + s / 2);
            g.DrawLine(Pens.LightGray, x + s / 2, y, x + s / 2, y + s / 2);
            g.DrawLine(Pens.LightGray, x + s / 4, y + s / 2, x + s / 4, y + s);
        } else if (b == 7) {
            g.DrawRectangle(Pens.White, x + 2, y + 2, s - 4, s - 4);
            g.DrawLine(Pens.White, x + 6, y + 10, x + 12, y + 4);
        } else if (b == 9) {
            g.FillRectangle(Brushes.White, x, y + s / 3, s, s / 3);
            using (Font f = new Font("Consolas", Math.Max(6, s / 4), FontStyle.Bold)) {
                g.DrawString("TNT", f, Brushes.Black, x + 2, y + s / 3);
            }
        } else if (b == 11) {
            g.FillRectangle(Brushes.Gray, x, y, s, s);
            g.FillRectangle(Brushes.Gold, x + 5, y + 6, 7, 6);
            g.FillRectangle(Brushes.Gold, x + 18, y + 16, 8, 7);
        }

        if (b != 10) {
            using (Pen border = new Pen(Color.FromArgb(45, Color.Black))) {
                g.DrawRectangle(border, x, y, s, s);
            }
        }
    }

    void DrawDuck(Graphics g, int x, int y) {
        Brush yellow = new SolidBrush(Color.FromArgb(255, 225, 25));
        Brush shade = new SolidBrush(Color.FromArgb(230, 185, 10));
        Brush orange = new SolidBrush(Color.FromArgb(255, 125, 0));

        int legOffset = (int)(Math.Sin(walkAnim) * 3);

        g.FillRectangle(orange, x + 5, y + 21 + legOffset, 4, 5);
        g.FillRectangle(orange, x + 13, y + 21 - legOffset, 4, 5);

        g.FillRectangle(yellow, x + 3, y + 11, 16, 11);
        g.FillRectangle(shade, x + (facingRight ? 5 : 9), y + 13, 8, 6);

        int headX = facingRight ? x + 8 : x + 2;
        g.FillRectangle(yellow, headX, y + 1, 12, 11);
        g.FillRectangle(yellow, headX + 4, y - 2, 4, 3);

        int eyeX = facingRight ? headX + 7 : headX + 3;
        g.FillRectangle(Brushes.Black, eyeX, y + 4, 2, 3);

        int beakX = facingRight ? headX + 11 : headX - 5;
        g.FillRectangle(orange, beakX, y + 6, 6, 4);

        yellow.Dispose();
        shade.Dispose();
        orange.Dispose();
    }

    void DrawHotbar(Graphics g) {
        int slotSize = 42;
        int totalW = slotSize * 9;
        int startX = (GameWidth - totalW) / 2;
        int startY = GameHeight - slotSize - 14;

        using (SolidBrush bg = new SolidBrush(Color.FromArgb(195, 35, 35, 35))) {
            g.FillRectangle(bg, startX - 4, startY - 4, totalW + 8, slotSize + 8);
        }

        using (Font f = new Font("Segoe UI", 8, FontStyle.Bold)) {
            for (int i = 0; i < 9; i++) {
                int sx = startX + i * slotSize;
                int blockId = hotbarTypes[i];
                DrawBlock(g, (byte)blockId, sx + 7, startY + 7, slotSize - 14);

                Pen border = (i == selectedSlot) ? new Pen(Color.White, 3) : new Pen(Color.Gray, 1);
                g.DrawRectangle(border, sx, startY, slotSize, slotSize);
                border.Dispose();

                g.DrawString((i + 1).ToString(), f, Brushes.LightGray, sx + 3, startY + 2);
                g.DrawString(inventory[blockId].ToString(), f, Brushes.White, sx + 22, startY + 26);
            }

            string label = blockNames[hotbarTypes[selectedSlot]];
            SizeF ts = g.MeasureString(label, f);
            g.DrawString(label, f, Brushes.White, (GameWidth - ts.Width) / 2, startY - 22);
        }
    }

    [STAThread]
    static void Main() {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new PaperottoCraft());
    }
}