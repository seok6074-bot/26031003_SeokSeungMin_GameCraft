
using System.Numerics;
using Vortice.Direct2D1;
using Vortice.Mathematics;
using Rect = Vortice.Mathematics.Rect;

// 키보드와 마우스 입력, 화면 그리기, 소리 재생을 담당합니다.
class GameMain : G2AppBase
{
    public override System.Drawing.Size ScreenSize => GameGlobal.ScreenSize;
    public override string GameName => GameGlobal.GameName;
    readonly GameWorld world = new();
    readonly Dictionary<string, G2Texture> textures = [];
    readonly Dictionary<string, System.Drawing.Size> sizes = [];
    readonly Dictionary<string, G2AudioSound> sounds = [];
    G2Font small = null!, normal = null!, title = null!, large = null!;
    ID2D1SolidColorBrush brush = null!;
    Vortice.DirectWrite.IDWriteTextFormat buttonFormat = null!;
    Vector2 camera;
    float progress, uiTime;
    bool muted, vacuum;
    const string MusicKey = "bgm_clean_sweep";
    // 시작 음량은 0~1입니다. 예를 들어 0.5f는 50%로 표시됩니다.
    float musicSetting = 1, effectsSetting = 1, warningSetting = 1;
    int activeSlider = -1;
    bool musicPaused;
    float musicVolume;
    // 방향키를 새로 눌렀을 때 이동과 별도로 조준 방향을 정합니다.
    static readonly (Keys Key, Vector2 Direction)[] AimKeys =
    [
        (Keys.W, -Vector2.UnitY), (Keys.A, -Vector2.UnitX),
        (Keys.S, Vector2.UnitY), (Keys.D, Vector2.UnitX)
    ];

    static readonly string[] TrashNames = ["bottle", "can", "dust", "paper", "peel", "wrapper"];
    static readonly Color4 White = new(.91f, .96f, 1, 1), Mint = new(.34f, .94f, .77f, 1), Gold = new(1, .79f, .35f, 1);
    // 실행 폴더의 resource에서 그림과 소리를 읽습니다. 파일 이름이 코드에서 쓰는 이름입니다.
    protected override void Initialize()
    {
        ClearColor = new(.035f, .065f, .09f, 1);
        var root = Path.Combine(AppContext.BaseDirectory, "resource");
        foreach (string file in Directory.GetFiles(root, "*.png", SearchOption.AllDirectories))
        {
            string key = Path.GetFileNameWithoutExtension(file); textures[key] = new G2Texture(file);
            using var img = System.Drawing.Image.FromFile(file); sizes[key] = img.Size;
        }
        foreach (string file in Directory.GetFiles(root, "*.wav", SearchOption.AllDirectories)) sounds[Path.GetFileNameWithoutExtension(file)] = new G2AudioSound(file);
        var warningPath = sounds["warning"].FilePath;
        sounds["robot_attack_warning"] = new G2AudioSound(warningPath);
        sounds["robot_arrival_warning"] = new G2AudioSound(warningPath);
        ApplyEffectVolumes();
        sounds[MusicKey].SetVolume(0);
        sounds[MusicKey].Play(true);
        world.Sound += Play;
        brush = RenderTarget.CreateSolidColorBrush(White);
        small = new("Malgun Gothic", 14); normal = new("Malgun Gothic", 18);
        large = new("Malgun Gothic", 30); title = new("Malgun Gothic", 70);
        buttonFormat = DWriteFactory.CreateTextFormat("Malgun Gothic", 18);
        buttonFormat.TextAlignment = Vortice.DirectWrite.TextAlignment.Center;
        buttonFormat.ParagraphAlignment = Vortice.DirectWrite.ParagraphAlignment.Center;
        camera = CameraTarget();
    }
    static bool IsRobotWarning(string key) => key is "robot_attack_warning" or "robot_arrival_warning";

    // 로봇 경고음은 일반 효과음과 별도의 슬라이더를 사용합니다.
    void ApplyEffectVolumes()
    {
        foreach (var (key, sound) in sounds)
        {
            if (key == MusicKey) continue;
            sound.SetVolume(muted ? 0 : IsRobotWarning(key) ? warningSetting : effectsSetting);
        }
    }

    void Play(string key)
    {
        if (!muted && sounds.TryGetValue(key, out var sound)) sound.Play();
    }
    bool Held(Keys key) => Input.IsKeyDown(key) || Input.IsKeyPress(key);
    bool Click(float x, float y, float w, float h) => Input.IsButtonDown(MouseButtons.Left) && Hover(x, y, w, h);
    bool Hover(float x, float y, float w, float h) { var p = Input.MousePosition; return p.X >= x && p.X <= x + w && p.Y >= y && p.Y <= y + h; }
    void Start()
    {
        world.Reset();
        camera = CameraTarget();
        progress = 0;
        Play("button_click");
    }
    Vector2 CameraTarget() => new(Math.Clamp(world.Player.X - 480, 0, GameWorld.Width - 960), Math.Clamp(world.Player.Y - 258, 0, GameWorld.Height - 516));
    // 현재 화면에 맞는 입력을 처리합니다. 실제 게임 진행은 플레이 화면에서만 갱신합니다.
    protected override void Update()
    {
        float dt = Math.Clamp((float)DeltaTime, 0, .1f); uiTime += dt;
        if (!IsActive)
        {
            if (world.State == GameWorld.Phase.Playing) { world.State = GameWorld.Phase.Paused; world.Suction = false; }
            if (vacuum) { sounds["vacuum_loop"].Stop(); vacuum = false; }
            activeSlider = -1;
            UpdateMusic(dt, false);
            return;
        }
        if (Input.IsKeyDown(Keys.M) || Click(806, 608, 140, 30))
        {
            muted = !muted;
            ApplyEffectVolumes();
            if (muted)
                foreach (var (key, sound) in sounds)
                    if (key != MusicKey) sound.Stop();
        }
        if (world.State == GameWorld.Phase.Title)
        {
            if (Input.IsKeyDown(Keys.Enter) || Click(66, 414, 330, 58)) Start();
            else if (Click(66, 486, 330, 42)) { Close(); return; }
        }
        else if (world.State == GameWorld.Phase.Playing)
        {
            if (Input.IsKeyDown(Keys.Escape) || Click(884, 20, 48, 48)) { world.State = GameWorld.Phase.Paused; world.Suction = false; }
            else UpdatePlay(dt);
        }
        else if (world.State == GameWorld.Phase.Paused)
        {
            UpdateVolumeSliders();
            if (Input.IsKeyDown(Keys.Escape) || Input.IsKeyDown(Keys.Enter) || Click(220, 420, 250, 42))
            {
                activeSlider = -1;
                world.State = GameWorld.Phase.Playing;
                Play("button_click");
            }
            else if (Input.IsKeyDown(Keys.R) || Click(490, 420, 250, 42))
            {
                activeSlider = -1;
                Start();
            }
            else if (Click(220, 473, 250, 42)) ReturnToTitle();
            else if (Click(490, 473, 250, 42)) { Close(); return; }
        }
        else
        {
            if (Input.IsKeyDown(Keys.Enter) || Input.IsKeyDown(Keys.R) || Click(340, 432, 280, 48)) Start();
            else if (Click(220, 489, 250, 37)) ReturnToTitle();
            else if (Click(490, 489, 250, 37)) { Close(); return; }
        }
        bool activeVacuum = world.State == GameWorld.Phase.Playing && world.Suction && !muted;
        if (activeVacuum != vacuum) { if (activeVacuum) sounds["vacuum_loop"].Play(true); else sounds["vacuum_loop"].Stop(); vacuum = activeVacuum; }
        UpdateMusic(dt, !muted);
    }
    void UpdatePlay(float dt)
    {
        int horizontal = (Held(Keys.D) ? 1 : 0) - (Held(Keys.A) ? 1 : 0);
        int vertical = (Held(Keys.S) ? 1 : 0) - (Held(Keys.W) ? 1 : 0);
        foreach (var (key, direction) in AimKeys)
            if (Input.IsKeyDown(key)) world.Facing = direction;

        world.Tick(dt, new Vector2(horizontal, vertical), Held(Keys.J), Held(Keys.K));

        // 카메라와 진행 막대는 실제 위치·값을 조금씩 따라갑니다.
        camera = Vector2.Lerp(camera, CameraTarget(), 1 - MathF.Exp(-8 * dt));
        progress += (world.Clean - progress) * (1 - MathF.Exp(-7 * dt));
    }

    void ReturnToTitle()
    {
        activeSlider = -1;
        foreach (var (key, sound) in sounds)
            if (key != MusicKey) sound.Stop();
        vacuum = false;
        world.Reset();
        world.State = GameWorld.Phase.Title;
        camera = CameraTarget();
        progress = 0;
        Play("button_click");
    }

    const float SliderX = 386, SliderWidth = 263;
    static float SliderY(int index) => 275 + index * 43;

    // 마우스 위치를 0~1 음량으로 바꾸고, 효과음 슬라이더를 놓으면 미리 듣습니다.
    void UpdateVolumeSliders()
    {
        if (Input.IsButtonDown(MouseButtons.Left))
        {
            activeSlider = -1;
            for (int i = 0; i < 3; i++)
                if (Hover(SliderX - 8, SliderY(i) - 7, SliderWidth + 16, 34)) activeSlider = i;
        }
        else if (!Input.IsButtonPress(MouseButtons.Left))
        {
            if (activeSlider == 2) Play("robot_attack_warning");
            else if (activeSlider == 1) Play("button_click");
            activeSlider = -1;
        }
        if (activeSlider < 0) return;

        float value = Math.Clamp((Input.MousePosition.X - SliderX) / SliderWidth, 0, 1);
        switch (activeSlider)
        {
            case 0: musicSetting = value; break;
            case 1: effectsSetting = value; break;
            case 2: warningSetting = value; break;
        }
        ApplyEffectVolumes();
    }

    // 화면과 음소거 상태에 따라 배경음악의 목표 음량을 정하고 서서히 조절합니다.
    void UpdateMusic(float dt, bool enabled)
    {
        var music = sounds[MusicKey];
        float target = enabled ? (world.State == GameWorld.Phase.Playing ? .28f : .14f) * musicSetting : 0;
        if (enabled && musicPaused) { music.Resume(); musicPaused = false; }
        musicVolume += (target - musicVolume) * (1 - MathF.Exp(-10 * dt));
        if (!enabled && musicVolume < .001f)
        {
            musicVolume = 0;
            if (!musicPaused) { music.Pause(); musicPaused = true; }
        }
        music.SetVolume(musicVolume);
    }
    void Fill(float x, float y, float w, float h, Color4 c) { brush.Color = c; RenderTarget.FillRectangle(new Rect(x, y, w, h), brush); }
    void Text(string text, float x, float y, float w, G2Font? font = null, Color4? color = null) => (font ?? normal).DrawText(text, new Rect(x, y, w, 100), color ?? White);
    void Sprite(string key, float x, float y, float w, float h, float alpha = 1)
    {
        var size = sizes[key];
        textures[key].Draw(new Rect(x, y, w, h), new Rect(0, 0, size.Width, size.Height),
            alpha, BitmapInterpolationMode.NearestNeighbor);
    }
    // 창고 좌표에서 카메라 위치를 빼고 상단 HUD 높이를 더해 화면 좌표로 바꿉니다.
    Vector2 Screen(Vector2 p) => p - camera + new Vector2(0, 90);
    void WorldSprite(string key, Vector2 p, float size, float alpha = 1) { var s = Screen(p); Sprite(key, s.X - size / 2, s.Y - size / 2, size, size, alpha); }
    void Shadow(Vector2 p, float w) { var s = Screen(p); Sprite("soft_shadow", s.X - w * .65f, s.Y + 5, w * 1.3f, 26, .85f); }
    // 게임 장면, 상단 HUD, 현재 메뉴 순서로 그립니다.
    protected override void Render()
    {
        if (world.State == GameWorld.Phase.Title)
        {
            DrawTitle();
            return;
        }
        DrawMap();
        DrawHud();
        if (world.State == GameWorld.Phase.Paused) DrawPause();
        else if (world.State is GameWorld.Phase.Won or GameWorld.Phase.Lost) DrawResult();
    }
    // 보이는 창고 타일과 장식, 로봇, 플레이어, 탄환을 그립니다.
    void DrawMap()
    {
        for (int y = Math.Max(0, (int)camera.Y / 64); y < Math.Min(19, (int)camera.Y / 64 + 10); y++)
        for (int x = Math.Max(0, (int)camera.X / 64); x < Math.Min(25, (int)camera.X / 64 + 16); x++)
        {
            string tile = ((x * 7 + y * 11) % 23) switch { 0 => "floor_crack", 1 => "floor_grate", 2 => "floor_speckle", _ => "floor_plain" };
            Sprite(tile, x * 64 - camera.X, y * 64 - camera.Y + 90, 64, 64);
        }
        var o = Screen(Vector2.Zero);
        Fill(o.X, o.Y, 1600, 28, new(.12f, .19f, .24f, 1)); Fill(o.X, o.Y + 1172, 1600, 28, new(.12f, .19f, .24f, 1));
        Fill(o.X, o.Y, 28, 1200, new(.12f, .19f, .24f, 1)); Fill(o.X + 1572, o.Y, 28, 1200, new(.12f, .19f, .24f, 1));
        foreach (var t in world.Litter) WorldSprite("trash_" + TrashNames[t.Kind], t.Position, 30);
        if (world.Suction)
        {
            var side = new Vector2(-world.Facing.Y, world.Facing.X);
            for (int i = 0; i < 13; i++)
            {
                float c = (uiTime * 2.6f + i * .173f) % 1;
                var s = Screen(world.Player + world.Facing * (110 - c * 85) + side * (MathF.Sin(i * 5.7f) * 34 * (1 - c)));
                Fill(s.X, s.Y, 4 + c * 3, 3, new(.45f, 1, .9f, .25f + c * .6f));
            }
            string direction = world.Facing.X < 0 ? "left_0" : world.Facing.X > 0 ? "right_1" : world.Facing.Y < 0 ? "up_0" : "down_0";
            WorldSprite("suction_" + direction, world.Player + world.Facing * 67, 90, .25f + .12f * MathF.Sin(uiTime * 23));
        }
        foreach (var robot in world.Robots)
            if (robot.Action == GameWorld.RobotAction.Warning) DrawAttackWarning(robot);

        var actors = new List<(float Y, Action Draw)>();
        foreach (var b in world.Obstacles) { var box = b; actors.Add((b.Y + b.H, () => { var s = Screen(new(box.X, box.Y)); Fill(s.X + 6, s.Y + box.H - 4, box.W, 12, new(0, 0, 0, .2f)); Sprite(box.W == 64 ? "barrel" : "crate_hazard", s.X, s.Y, box.W, box.H); })); }
        foreach (var robot in world.Robots)
            actors.Add((robot.Position.Y + 22, () => DrawRobot(robot)));
        actors.Add((world.Player.Y + 20, DrawPlayer)); foreach (var actor in actors.OrderBy(a => a.Y)) actor.Draw();
        foreach (var b in world.Bullets) WorldSprite("trash_bullet_" + ((int)(uiTime * 15) % 3), b.Position, 25);
        foreach (var shot in world.EnemyShots)
        {
            var tail = Screen(shot.Position - shot.Direction * 19);
            var head = Screen(shot.Position);
            brush.Color = new Color4(1, .32f, .66f, .75f);
            RenderTarget.DrawLine(tail, head, brush, 4);
            WorldSprite("robot_pulse", shot.Position, 23);
        }
        foreach (var e in world.Effects)
        {
            if (e.Kind == "arrival")
            {
                var p = Screen(e.Position); float a = .35f + .3f * MathF.Sin(uiTime * 22);
                Sprite("arrival_ring", p.X - 47, p.Y + 4, 94, 50, a);
                Text("로봇 등장", p.X - 35, p.Y - 57, 110, small, Gold);
            }
            else if (e.Kind == "broken") DrawRobotBreak(e);
            else WorldSprite(e.Kind + "_" + Math.Clamp((int)((1 - e.Life / e.Duration) * 4), 0, 3), e.Position, 65, Math.Min(1, e.Life * 6));
        }
        DrawMinimap(); Fill(0, 606, 960, 34, new(.035f, .065f, .09f, .98f));
        if (world.State == GameWorld.Phase.Playing)
        {
            DrawCard(16, 102, 278, 34, new(.05f, .09f, .13f, .92f));
            Sprite("icon_robot", 24, 108, 22, 22);
            string robotStatus = world.Robots.Count >= GameWorld.MaxRobots
                ? "등장 한도 도달"
                : $"다음 등장 {MathF.Ceiling(world.SpawnCountdown):0}초";
            Text($"로봇 {world.Robots.Count}/{GameWorld.MaxRobots}   ·   {robotStatus}", 54, 108, 237, small, Gold);
        }
        Text("WASD 이동     J 흡입     K 발사     ESC 일시정지", 22, 613, 520, small);

        Button(muted ? "M   소리 꺼짐" : "M   소리 켜짐", 806, 608, 140, 30);
        if (world.State == GameWorld.Phase.Playing && world.Ammo == 0 && world.TimeLeft > 170) Text("J를 누른 채 쓰레기 쪽을 바라보세요", 280, 550, 500, normal, Gold);
    }
    static readonly Color4 RangedColor = new(1, .40f, .72f, 1);
    static readonly Color4 ChargerColor = new(1, .57f, .23f, 1);
    static readonly Color4 BasicColor = new(.66f, .84f, .96f, 1);

    // 로봇 이름, 색, 그림을 여기서 정하면 월드와 미니맵에도 함께 적용됩니다.
    static (string Label, Color4 Color, string Sprite) RobotStyle(GameWorld.RobotType type) => type switch
    {
        GameWorld.RobotType.Charger => ("돌진형", ChargerColor, "robot_charger"),
        GameWorld.RobotType.Ranged => ("사격형", RangedColor, "robot_marksman"),
        _ => ("기본형", BasicColor, "robot_normal")
    };

    // 실제 로봇 그림을 네 조각으로 나눠 날아가게 한 뒤, 아래에 잔해를 남깁니다.
    void DrawRobotBreak(GameWorld.Effect effect)
    {
        var (_, color, sprite) = RobotStyle(effect.BrokenRobotType);
        var center = Screen(effect.Position);
        float age = 1 - effect.Life / effect.Duration;
        float fade = Math.Min(1, effect.Life * 4);
        var spriteSize = sizes[sprite];
        float halfWidth = spriteSize.Width * .5f;
        float halfHeight = spriteSize.Height * .5f;
        float spread = 12 + 48 * age;

        // 파괴된 로봇 자신의 그림을 잘라 바닥 잔해에도 사용합니다.
        for (int i = 0; i < 4; i++)
        {
            int column = i % 2;
            int row = i / 2;
            float x = center.X + (column == 0 ? -spread : spread);
            float y = center.Y + (row == 0 ? -spread : spread) * .72f - MathF.Sin(age * MathF.PI) * 13;
            float pieceSize = 30 - age * 16;
            var region = new Rect(column * halfWidth, row * halfHeight, halfWidth, halfHeight);

            // 원래 몸체의 네 조각을 살짝 벌려 눕힙니다.
            // 돌진형의 주황 장갑과 사격형의 분홍 포대가 잔해에도 남습니다.
            float wreckX = center.X + (column == 0 ? -16 : 16);
            float wreckY = center.Y + (row == 0 ? -8 : 9) + 9;
            var wreckPiece = new Rect(wreckX - 16, wreckY - 9, 32, 18);
            float wreckOpacity = Math.Min(age * 5, 1) * fade;
            textures[sprite].Draw(wreckPiece, region, wreckOpacity, BitmapInterpolationMode.NearestNeighbor);
            var destination = new Rect(x - pieceSize / 2, y - pieceSize / 2, pieceSize, pieceSize);
            textures[sprite].Draw(destination, region, fade * (1 - age), BitmapInterpolationMode.NearestNeighbor);
        }

        // 초기 섬광과 불꽃만 짧게 표시해 남은 탄환과 공격 예고를 가리지 않습니다.
        if (age >= .55f) return;
        float flash = 1 - age / .55f;
        if (effect.BrokenRobotType == GameWorld.RobotType.Ranged)
        {
            float radius = 13 + age * 76;
            brush.Color = new Color4(color.R, color.G, color.B, flash * .8f);
            RenderTarget.DrawEllipse(new Ellipse(center, radius, radius * .8f), brush, 2);
        }

        int sparkCount = effect.BrokenRobotType == GameWorld.RobotType.Charger ? 12 : 8;
        for (int i = 0; i < sparkCount; i++)
        {
            float angle = i * MathF.Tau / sparkCount + .25f;
            var direction = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
            var spark = center + direction * (8 + age * (i % 2 == 0 ? 106 : 85));
            brush.Color = new Color4(color.R, color.G, color.B, flash);
            RenderTarget.DrawLine(spark, spark + direction * (5 + 9 * flash), brush, 2);
        }
    }

    // 사격형은 분홍 조준선, 돌진형은 주황 경로를 그립니다.
    void DrawAttackWarning(GameWorld.Robot robot)
    {
        bool ranged = robot.Type == GameWorld.RobotType.Ranged;
        float reach = ranged ? GameWorld.ShotRange : GameWorld.DashSpeed * GameWorld.DashDuration;
        Vector2 start = Screen(robot.Position);
        Vector2 end = Screen(world.AttackEnd(robot.Position, robot.Aim, reach, ranged ? 7 : 20));
        var color = ranged ? RangedColor : ChargerColor;
        float opacity = .42f + .22f * MathF.Sin(uiTime * 22);
        brush.Color = new Color4(color.R, color.G, color.B, opacity);
        RenderTarget.DrawLine(start, end, brush, ranged ? 2 : 23);
        brush.Color = color;
        RenderTarget.DrawLine(start, end, brush, ranged ? 1 : 2);
    }

    // 로봇 종류와 공격 상태에 맞는 이미지, 색, 체력 표시를 그립니다.
    void DrawRobot(GameWorld.Robot robot)
    {
        Shadow(robot.Position, 46);
        var (name, color, sprite) = RobotStyle(robot.Type);
        bool ranged = robot.Type == GameWorld.RobotType.Ranged;
        var s = Screen(robot.Position);
        bool warning = robot.Action == GameWorld.RobotAction.Warning;
        bool staggered = robot.Action == GameWorld.RobotAction.Recovering && robot.Type == GameWorld.RobotType.Charger;
        if (warning || robot.Action == GameWorld.RobotAction.Dashing)
            Sprite("arrival_ring", s.X - 37, s.Y + 5, 74, 38, .65f);


        float bob = staggered ? 2 : MathF.Sin(uiTime * 7 + robot.Position.X) * 1.3f;
        WorldSprite(sprite, robot.Position + new Vector2(0, bob), 65,
            robot.Flash > 0 && (int)(robot.Flash * 26) % 2 == 0 ? .55f : 1);

        DrawCard(s.X - 34, s.Y - 62, 68, 29, new(.04f, .06f, .09f, .92f));
        string label = warning ? (ranged ? "조준 중" : "돌진 예고")
            : staggered ? "멈춤" : name;
        Text(label, s.X - 28, s.Y - 60, 64, small, warning ? White : color);
        for (int i = 0; i < 3; i++)
            Fill(s.X - 26 + i * 18, s.Y - 39, 16, 3, i < robot.Health ? color : new(.23f, .30f, .36f, 1));
    }

    // 플레이어가 조준하는 방향에 따라 청소기 이미지와 그리는 순서를 바꿉니다.
    void DrawPlayer()
    {
        Shadow(world.Player, 38);
        float bob = MathF.Sin(world.Walk) * Math.Min(3, world.Velocity.Length() / 70);
        float alpha = world.Invincible > 0 && (int)(world.Invincible * 15) % 2 == 0 ? .35f : 1;
        var pose = world.Player + new Vector2(0, bob);
        string direction = world.Facing.X < 0 ? "left" : world.Facing.X > 0 ? "right"
            : world.Facing.Y < 0 ? "up" : "down";
        var nozzle = pose + world.Facing * (world.Suction ? 34 : 29);
        if (direction == "up") WorldSprite("vacuum_mk2_up", nozzle, 52, alpha);
        WorldSprite("player_body_mk2", pose, 62, alpha);
        if (direction != "up") WorldSprite("vacuum_mk2_" + direction, nozzle, 52, alpha);

    }
    // 체력, 청소율, 남은 시간, 탄약은 화면 상단에 고정해 표시합니다.
    void DrawHud()
    {
        Fill(0, 0, 960, 90, new(.045f, .08f, .11f, 1));
        DrawCard(12, 10, 184, 66, new(.10f, .17f, .22f, 1));
        DrawCard(204, 10, 306, 66, new(.10f, .17f, .22f, 1));
        DrawCard(518, 10, 174, 66, new(.10f, .17f, .22f, 1));
        DrawCard(700, 10, 174, 66, new(.10f, .17f, .22f, 1));
        Text("체력", 28, 16, 150, small, Mint);
        for (int i = 0; i < GameWorld.InitialHealth; i++) Sprite(i < world.Health ? "icon_heart_full" : "icon_heart_empty", 28 + i * 28, 43, 24, 24);
        Text($"청소율  {world.Clean:0}% / {GameWorld.TargetCleanPercent}%", 215, 18, 280, normal, world.Clean >= 70 ? Gold : White);
        Fill(216, 51, 278, 14, new(.055f, .1f, .13f, 1)); Fill(216, 51, 278 * progress / 100, 14, world.Clean >= 70 ? Gold : Mint);
        Fill(216 + 278 * GameWorld.TargetCleanPercent / 100f, 48, 2, 20, White); Sprite("icon_timer", 526, 28, 28, 28);
        int seconds = (int)MathF.Ceiling(world.TimeLeft);
        Text($"{seconds / 60:00}:{seconds % 60:00}", 566, 27, 110, large, seconds <= 30 ? Gold : White);
        Sprite("icon_ammo", 706, 28, 28, 28); Text($"{world.Ammo}", 746, 27, 115, large, world.EmptyFlash > 0 ? Gold : Mint);
        if (world.State == GameWorld.Phase.Playing)
        {
            Button("", 884, 20, 48, 48);
            Sprite("icon_pause", 896, 32, 24, 24);
        }
    }
    // 창고 전체를 축소해 쓰레기와 두 종류의 로봇 위치를 보여 줍니다.
    void DrawMinimap()
    {
        const float x = 786, y = 456, scale = .09f;
        DrawCard(x - 12, y - 32, 168, 149, new(.04f, .07f, .1f, .94f));
        float viewX = x + camera.X * scale, viewY = y + camera.Y * scale;
        brush.Color = new(.47f, .83f, .97f, .65f);
        RenderTarget.DrawRectangle(new Rect(viewX, viewY, 960 * scale, 516 * scale), brush, 1);
        foreach (var b in world.Obstacles) Fill(x + b.X * scale, y + b.Y * scale, b.W * scale, b.H * scale, new(.35f, .45f, .5f, 1));
        foreach (var t in world.Litter) Fill(x + t.Position.X * scale, y + t.Position.Y * scale, 2, 2, Gold);
        foreach (var r in world.Robots) Fill(x + r.Position.X * scale - 2, y + r.Position.Y * scale - 2, 4, 4, RobotStyle(r.Type).Color);
        Fill(x + world.Player.X * scale - 3, y + world.Player.Y * scale - 3, 6, 6, Mint); Fill(x, y - 19, 5, 5, Mint);
        Text("나", x + 8, y - 27, 25, small);
        Fill(x + 31, y - 19, 5, 5, Gold);
        Text("쓰레기", x + 39, y - 27, 56, small);
        Fill(x + 91, y - 19, 5, 5, new(1, .4f, .5f, 1));
        Text("로봇", x + 99, y - 27, 45, small);
    }
    void DrawCard(float x, float y, float width, float height, Color4 color)
    {
        var rounded = new RoundedRectangle { Rect = new Rect(x, y, width, height), RadiusX = 9, RadiusY = 9 };
        brush.Color = color;
        RenderTarget.FillRoundedRectangle(rounded, brush);
        brush.Color = new Color4(.34f, .68f, .75f, .30f);
        RenderTarget.DrawRoundedRectangle(rounded, brush, 1);
    }
    void Panel()
    {
        Fill(0, 90, 960, 516, new(.015f, .035f, .055f, .82f)); DrawCard(180, 146, 600, 396, new(.055f, .1f, .135f, .98f));
    }
    void Button(string label, float x, float y, float w, float h)
    {
        bool hot = Hover(x, y, w, h);
        DrawCard(x, y, w, h, hot ? new(.13f, .30f, .34f, 1) : new(.09f, .19f, .24f, 1));
        
        brush.Color = hot ? Mint : White; RenderTarget.DrawText(label, buttonFormat, new Rect(x, y, w, h), brush);
    }
    // 타이틀은 왼쪽 메뉴와 오른쪽 창고 장면으로 구성합니다.
    // 좌표를 바꿀 때는 Update의 타이틀 버튼 클릭 위치도 함께 수정합니다.
    void DrawTitle()
    {
        Fill(0, 0, 960, 640, new(.025f, .045f, .06f, 1));
        DrawTitleWarehouse();

        // 제목 아래에 어두운 그림자를 한 번 더 그려 글자를 강조합니다.
        Text("청소기", 67, 102, 400, title, new(.02f, .08f, .09f, 1));
        Text("대소동", 67, 178, 400, title, new(.02f, .08f, .09f, 1));
        Text("청소기", 62, 97, 400, title, White);
        Text("대소동", 62, 173, 400, title, Mint);
        Text("CLEAN SWEEP", 66, 65, 330, small, Gold);

        Text("고장 난 창고. 청소는 당신 몫.", 66, 276, 390, normal);
        Text("쓰레기를 모아, 탄약으로 되돌려 주세요.", 66, 310, 400, small, new(.58f, .70f, .74f, 1));

        string time = $"{GameWorld.RoundSeconds / 60:00}:{GameWorld.RoundSeconds % 60:00}";
        Text($"{time} 안에  {GameWorld.TargetCleanPercent}% 청소", 66, 357, 375, normal, Gold);

        DrawTitleMenuButton("청소 시작", "ENTER", 66, 414, 330, 58, true);
        DrawTitleMenuButton("게임 종료", "", 66, 486, 330, 42, false);

        Fill(66, 561, 828, 1, new(.18f, .29f, .33f, 1));
        Text("WASD  이동     J  흡입     K  발사", 66, 583, 600, small, new(.64f, .75f, .78f, 1));
        Button(muted ? "M   소리 꺼짐" : "M   소리 켜짐", 806, 608, 140, 30);
    }

    void DrawTitleMenuButton(string label, string shortcut, float x, float y, float width, float height, bool primary)
    {
        bool hovered = Hover(x, y, width, height);
        var color = primary ? Mint : new Color4(.38f, .53f, .59f, 1);
        Fill(x + 4, y + 5, width, height, new(.01f, .02f, .03f, 1));
        Fill(x, y, width, height, hovered ? new(.14f, .25f, .28f, 1) : new(.07f, .13f, .16f, 1));
        Fill(x, y, primary ? 5 : 2, height, color);
        Fill(x, y + height - 1, width, 1, new(.24f, .43f, .47f, 1));
        Text(hovered ? ">  " + label : label, x + 23, y + (height - 26) / 2, 220, normal, primary ? Mint : White);
        Text(shortcut, x + width - 83, y + (height - 21) / 2, 75, small, new(.67f, .80f, .80f, 1));
    }

    // 기존 픽셀 리소스로 만든 짧은 시연 장면입니다. 실제 게임 상태를 변경하지 않습니다.
    void DrawTitleWarehouse()
    {
        const int left = 466, top = 108, floor = 466;
        Fill(left, top, 448, 410, new(.055f, .09f, .115f, 1));

        // 창고 철제 셔터와 천장 조명.
        Fill(left + 32, top + 12, 370, 144, new(.035f, .06f, .08f, 1));
        for (int y = top + 24; y < top + 150; y += 12)
            Fill(left + 38, y, 358, 3, new(.10f, .15f, .18f, 1));
        Fill(left + 32, top + 12, 7, 148, new(.17f, .24f, .27f, 1));
        Fill(left + 396, top + 12, 7, 148, new(.17f, .24f, .27f, 1));

        for (int y = 272; y < 512; y += 48)
        for (int x = left; x < 914; x += 48)
        {
            string tile = (x / 48 + y / 48) % 7 == 0 ? "floor_crack" : "floor_plain";
            Sprite(tile, x, y, 48, 48, .50f);
        }

        // 경고선은 같은 크기의 사각형을 계단처럼 배치해 픽셀 스타일을 유지합니다.
        Fill(left, 264, 448, 8, new(.05f, .08f, .10f, 1));
        for (int x = left + 6; x < 910; x += 24)
            Fill(x, 264, 12, 8, new(.71f, .48f, .18f, 1));
        Fill(left, 510, 448, 8, new(.04f, .07f, .09f, 1));
        for (int x = left + 6; x < 910; x += 24)
            Fill(x, 510, 12, 8, new(.71f, .48f, .18f, 1));

        // 주황 경고등은 부드러운 화면 보간 없이 밝기만 바뀝니다.
        float blink = .58f + .28f * MathF.Sin(uiTime * 3);
        Fill(668, 95, 52, 13, new(.15f, .19f, .21f, 1));
        Fill(676, 98, 36, 7, new(1, .57f, .23f, blink));
        Fill(658, 112, 72, 8, new(.9f, .47f, .15f, .06f + blink * .06f));

        Sprite("crate_hazard", 809, 282, 82, 82);
        Sprite("barrel", 481, 387, 59, 72);
        Sprite("trash_paper", 764, 426, 30, 30);
        Sprite("trash_bottle", 819, 461, 31, 31);

        float bob = MathF.Sin(uiTime * 4) * 2;
        Sprite("soft_shadow", 569, floor - 25, 116, 30, .8f);
        Sprite("player_body_mk2", 570, floor - 131 + bob, 112, 112);
        Sprite("vacuum_mk2_right", 632, floor - 85 + bob, 77, 77);
        Sprite("soft_shadow", 737, 372, 90, 29, .8f);
        Sprite("robot_charger", 728, 300 + MathF.Sin(uiTime * 3) * 2, 100, 100);
        Sprite("robot_marksman", 819, 383 + MathF.Sin(uiTime * 3 + 2) * 2, 76, 76);

        // 종이 조각을 노즐 쪽으로 이동시켜 흡입 장면을 보여 줍니다.
        for (int i = 0; i < 3; i++)
        {
            float phase = (uiTime * .34f + i / 3f) % 1;
            float x = 758 - phase * 72;
            float y = 454 - phase * 14 + MathF.Sin(phase * MathF.PI) * 8;
            Sprite(i == 1 ? "trash_wrapper" : "trash_paper", x, y, 15 + 7 * (1 - phase), 15 + 7 * (1 - phase), 1 - phase * .7f);
        }

        // 작은 먼지 점은 천천히 떠다닙니다.
        for (int i = 0; i < 18; i++)
        {
            float x = left + 12 + (i * 79 % 410);
            float y = top + 40 + (i * 47 + uiTime * (4 + i % 3)) % 320;
            Fill(x, y, 2, 2, new(.55f, .78f, .78f, .12f));
        }

        // 창고 바깥 테두리에 그림자를 넣어 메뉴 영역과 연결합니다.
        Fill(left - 12, top, 12, 410, new(.015f, .03f, .04f, .70f));
        Fill(left + 448, top, 12, 410, new(.015f, .03f, .04f, .70f));
        Fill(left - 12, 518, 472, 8, new(.015f, .03f, .04f, .9f));
    }

    // 버튼의 클릭 위치도 바꾸려면 위의 Update 메서드를 함께 수정합니다.
    void DrawPause()
    {
        Panel();
        Text("일시정지", 220, 176, 320, large);
        Text(muted ? "음량 설정 · 음소거 중 (M)" : "음량 설정", 220, 228, 480, normal, Mint);
        DrawVolumeSlider("배경음악", musicSetting, 0);
        DrawVolumeSlider("효과음", effectsSetting, 1);
        DrawVolumeSlider("로봇 경고음", warningSetting, 2);
        Button("계속하기    ESC", 220, 420, 250, 42);
        Button("처음부터    R", 490, 420, 250, 42);
        Button("타이틀로 돌아가기", 220, 473, 250, 42);
        Button("게임 종료", 490, 473, 250, 42);
    }

    // 슬라이더 위치는 SliderX와 SliderY를 사용해 클릭 위치와 일치시킵니다.
    void DrawVolumeSlider(string label, float value, int index)
    {
        float y = SliderY(index);
        Text(label, 220, y - 3, 152, small);
        Fill(SliderX, y + 7, SliderWidth, 5, new(.24f, .33f, .39f, 1));
        if (value > 0) Fill(SliderX, y + 7, SliderWidth * value, 5, Mint);
        DrawCard(SliderX + SliderWidth * value - 6, y + 1, 12, 17,
            activeSlider == index ? White : Mint);
        Text($"{value:P0}", 675, y - 3, 70, small, White);
    }
    void DrawResult()
    {
        Panel(); bool win = world.State == GameWorld.Phase.Won; 
        Text(win ? "창고 청소 완료!" : "다시 도전해 볼까요?", 249, 222, 520, large, win ? Mint : Gold);
        Text(win ? "덕분에 창고가 다시 깨끗해졌어요." : world.Health <= 0 ? "체력이 모두 소진되었습니다." : "제한 시간이 끝났습니다.", 249, 278, 500);
        Text($"청소율       {world.Clean:0}%\n플레이 시간   {GameWorld.RoundSeconds - world.TimeLeft:0}초\n정지한 로봇   {world.Destroyed}대", 290, 326, 420); Button("다시 시작    ENTER", 340, 432, 280, 48);
        Button("타이틀로 돌아가기", 220, 489, 250, 37);
        Button("게임 종료", 490, 489, 250, 37);
    }
    public override void Dispose()
    {
        world.Sound -= Play; foreach (var s in sounds.Values) s.Dispose(); foreach (var t in textures.Values) t.Dispose();
        small?.Dispose(); normal?.Dispose(); large?.Dispose(); title?.Dispose(); brush?.Dispose(); buttonFormat?.Dispose(); base.Dispose();
    }
}
