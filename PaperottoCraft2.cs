using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

class PaperottoCraft : Form {
    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    protected override void OnHandleCreated(EventArgs e) {
        base.OnHandleCreated(e);
        int policy = 1; // Bordo Windows 7 Basic
        DwmSetWindowAttribute(this.Handle, 2, ref policy, 4);
    }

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
    float dayTime = 0.25f; // Ciclo giorno/notte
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
        this.Text = "PaperottoCraft - Windows 7 Basic Edition";
        this.ClientSize = new Size(960, 600);
        this.StartPosition = FormStartPosition.CenterScreen;
        this.DoubleBuffered = true;
        this.SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);

        GenerateWorld();

        // Scorta iniziale per costruire subito + blocchi raccolti scavando
        for (int i = 1; i <= 9; i++) inventory[i] = 32;
        inventory[9] = 10; // 10 TNT

        gameTimer = new Timer();
        gameTimer.Interval = 16; // ~60 FPS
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
                    if (y >= waterLevel) world[x, y] = 10; // Acqua nelle valli
                    else world[x, y] = 0;
                } else if (y == surfaceY) {
                    world[x, y] = (y >= waterLevel) ? (byte)2 : (byte)1;
                } else if (y < surfaceY + 4) {
                    world[x, y] = 2; // Terra
                } else {
                    // Grotte e vene d'oro
                    double cave = Math.Sin(x * 0.25 + seed2) * Math.Cos(y * 0.28 + seed1);
                    if (cave > 0.68 && y > surfaceY + 6 && y < WORLD_H - 3) {
                        world[x, y] = 0;
                    } else if (y > surfaceY + 8 && rng.Next(100) < 4) {
                        world[x, y] = 11; // Oro
                    } else {
                        world[x, y] = 3; // Pietra
                    }
                }
            }

            // Alberi sulla terraferma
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
                x += 3; // Spazio tra gli alberi
            }
        }

        // Posiziona il paperotto al centro del mondo sopra il terreno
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
        return b != 0 && b != 8 && b != 10; // Aria, Torcia e Acqua sono attraversabili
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

        // Movimento X + collisioni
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

        // Aggiorna TNT attive
        for (int i = tnts.Count - 1; i >= 0; i--) {
            tnts[i].timer--;
            if (tnts[i].timer <= 0) {
                Explode(tnts[i].gx, tnts[i].gy);
                tnts.RemoveAt(i);
            }
        }

        // Aggiorna particelle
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
        camX = px + pw / 2 - this.ClientSize.Width / 2;
        camY = py + ph / 2 - this.ClientSize.Height / 2;
        if (camX < 0) camX = 0;
        if (camY < 0) camY = 0;
        float maxX = WORLD_W * TILE - this.ClientSize.Width;
        float maxY = WORLD_H * TILE - this.ClientSize.Height;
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
                            tnts.Add(new ActiveTnt { gx = x, gy = y, timer = 15 }); // Reazione a catena!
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

    protected override void OnMouseMove(MouseEventArgs e) {
        mousePos = e.Location;
    }

    protected override void OnMouseDown(MouseEventArgs e) {
        mousePos = e.Location;
        UpdateHover();
        if (!inReach) return;

        if (e.Button == MouseButtons.Left) {
            // Tasto sinistro: elimina blocco (o innesca TNT se cliccata)
            byte target = world[hoverX, hoverY];
            if (target != 0 && target != 10) {
                if (target == 9) {
                    // Innesca TNT
                    tnts.Add(new ActiveTnt { gx = hoverX, gy = hoverY, timer = 55 });
                    world[hoverX, hoverY] = 0;
                } else {
                    int drop = (target == 11) ? 8 : target; // L'oro dà torce luminose
                    if (drop <= 9) inventory[drop]++;
                    SpawnParticles(hoverX, hoverY, GetBlockColor(target), 10);
                    world[hoverX, hoverY] = 0;
                }
            }
        } else if (e.Button == MouseButtons.Right) {
            // Tasto destro: piazza blocco selezionato
            int blockToPlace = hotbarTypes[selectedSlot];
            byte current = world[hoverX, hoverY];
            if ((current == 0 || current == 10) && inventory[blockToPlace] > 0) {
                world[hoverX, hoverY] = (byte)blockToPlace;
                if (CheckCollision(px, py)) {
                    // Impedisce di incastrare il paperotto nel blocco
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
        if (e.KeyCode == Keys.T) dayTime = (dayTime + 0.25f) % 1f; // Salta tra giorno e notte

        if (e.KeyCode >= Keys.D1 && e.KeyCode <= Keys.D9) {
            selectedSlot = e.KeyCode - Keys.D1;
        }
    }

    protected override void OnKeyUp(KeyEventArgs e) {
        if (e.KeyCode == Keys.A || e.KeyCode == Keys.Left) keyLeft = false;
        if (e.KeyCode == Keys.D || e.KeyCode == Keys.Right) keyRight = false;
        if (e.KeyCode == Keys.W || e.KeyCode == Keys.Up || e.KeyCode == Keys.Space) keyJump = false;
    }

    protected override void OnPaint(PaintEventArgs e) {
        Graphics g = e.Graphics;
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;

        // Cielo dinamico giorno/notte
        float daylight = (float)Math.Max(0.15, Math.Sin(dayTime * Math.PI));
        Color sky = Color.FromArgb(
            (int)(125 * daylight),
            (int)(195 * daylight),
            (int)(255 * daylight)
        );
        g.Clear(sky);

        float camX, camY;
        GetCamera(out camX, out camY);

        int startX = Math.Max(0, (int)(camX / TILE));
        int endX = Math.Min(WORLD_W - 1, (int)((camX + this.ClientSize.Width) / TILE) + 1);
        int startY = Math.Max(0, (int)(camY / TILE));
        int endY = Math.Min(WORLD_H - 1, (int)((camY + this.ClientSize.Height) / TILE) + 1);

        // Disegna blocchi visibili
        for (int x = startX; x <= endX; x++) {
            for (int y = startY; y <= endY; y++) {
                byte b = world[x, y];
                if (b == 0) continue;
                int sx = (int)(x * TILE - camX);
                int sy = (int)(y * TILE - camY);
                DrawBlock(g, b, sx, sy, TILE);
            }
        }

        // Disegna TNT innescate lampeggianti
        foreach (ActiveTnt t in tnts) {
            int sx = (int)(t.gx * TILE - camX);
            int sy = (int)(t.gy * TILE - camY);
            if ((t.timer / 5) % 2 == 0) {
                g.FillRectangle(Brushes.White, sx, sy, TILE, TILE);
            } else {
                DrawBlock(g, 9, sx, sy, TILE);
            }
        }

        // Disegna il Paperotto Giallo 8-bit
        DrawDuck(g, (int)(px - camX), (int)(py - camY));

        // Particelle
        foreach (Particle p in particles) {
            using (SolidBrush br = new SolidBrush(p.col)) {
                g.FillRectangle(br, p.x - camX, p.y - camY, 4, 4);
            }
        }

        // Cursore selezione blocco
        if (inReach) {
            int hx = (int)(hoverX * TILE - camX);
            int hy = (int)(hoverY * TILE - camY);
            using (Pen pen = new Pen(Color.FromArgb(220, Color.White), 2)) {
                g.DrawRectangle(pen, hx, hy, TILE, TILE);
            }
        }

        // Oscuramento notturno con alone delle torce
        if (daylight < 0.65f) {
            int alpha = (int)((0.65f - daylight) * 230);
            using (SolidBrush nightBrush = new SolidBrush(Color.FromArgb(alpha, 8, 12, 28))) {
                g.FillRectangle(nightBrush, 0, 0, this.ClientSize.Width, this.ClientSize.Height);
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

        // Hotbar in basso (stile Minecraft)
        DrawHotbar(g);
    }

    void DrawBlock(Graphics g, byte b, int x, int y, int s) {
        using (SolidBrush br = new SolidBrush(GetBlockColor(b))) {
            if (b == 8) {
                // Torcia
                g.FillRectangle(Brushes.SaddleBrown, x + s * 3 / 7, y + s / 3, s / 6, s * 2 / 3);
                g.FillRectangle(Brushes.Gold, x + s * 3 / 7 - 1, y + s / 5, s / 6 + 2, s / 5);
                return;
            }
            g.FillRectangle(br, x, y, s, s);
        }

        if (b == 1) {
            // Terra sotto il manto erboso
            using (SolidBrush dirt = new SolidBrush(Color.FromArgb(134, 96, 67))) {
                g.FillRectangle(dirt, x, y + s / 3, s, s - s / 3);
            }
        } else if (b == 6) {
            // Linee dei mattoni
            g.DrawLine(Pens.LightGray, x, y + s / 2, x + s, y + s / 2);
            g.DrawLine(Pens.LightGray, x + s / 2, y, x + s / 2, y + s / 2);
            g.DrawLine(Pens.LightGray, x + s / 4, y + s / 2, x + s / 4, y + s);
        } else if (b == 7) {
            // Riflessi del vetro
            g.DrawRectangle(Pens.White, x + 2, y + 2, s - 4, s - 4);
            g.DrawLine(Pens.White, x + 6, y + 10, x + 12, y + 4);
        } else if (b == 9) {
            // Fascia bianca della TNT
            g.FillRectangle(Brushes.White, x, y + s / 3, s, s / 3);
            using (Font f = new Font("Consolas", Math.Max(6, s / 4), FontStyle.Bold)) {
                g.DrawString("TNT", f, Brushes.Black, x + 2, y + s / 3);
            }
        } else if (b == 11) {
            // Pepite d'oro nella pietra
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
        // Paperotto giallo 8-bit a blocchi netti
        Brush yellow = new SolidBrush(Color.FromArgb(255, 225, 25));
        Brush shade = new SolidBrush(Color.FromArgb(230, 185, 10));
        Brush orange = new SolidBrush(Color.FromArgb(255, 125, 0));

        int legOffset = (int)(Math.Sin(walkAnim) * 3);

        // Zampe arancioni animate
        g.FillRectangle(orange, x + 5, y + 21 + legOffset, 4, 5);
        g.FillRectangle(orange, x + 13, y + 21 - legOffset, 4, 5);

        // Corpo
        g.FillRectangle(yellow, x + 3, y + 11, 16, 11);
        // Ala
        g.FillRectangle(shade, x + (facingRight ? 5 : 9), y + 13, 8, 6);

        // Testa
        int headX = facingRight ? x + 8 : x + 2;
        g.FillRectangle(yellow, headX, y + 1, 12, 11);

        // Ciuffetto 8-bit sulla testa
        g.FillRectangle(yellow, headX + 4, y - 2, 4, 3);

        // Occhio nero
        int eyeX = facingRight ? headX + 7 : headX + 3;
        g.FillRectangle(Brushes.Black, eyeX, y + 4, 2, 3);

        // Becco arancione
        int beakX = facingRight ? headX + 11 : headX - 5;
        g.FillRectangle(orange, beakX, y + 6, 6, 4);

        yellow.Dispose();
        shade.Dispose();
        orange.Dispose();
    }

    void DrawHotbar(Graphics g) {
        int slotSize = 42;
        int totalW = slotSize * 9;
        int startX = (this.ClientSize.Width - totalW) / 2;
        int startY = this.ClientSize.Height - slotSize - 14;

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
            g.DrawString(label, f, Brushes.White, (this.ClientSize.Width - ts.Width) / 2, startY - 22);
        }
    }

    [STAThread]
    static void Main() {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new PaperottoCraft());
    }
}