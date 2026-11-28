using System.Numerics;

// 게임 규칙과 충돌을 담당합니다. 화면에 그리는 방법은 GameMain.cs에서 정합니다.
internal sealed class GameWorld
{
    // 게임 설정값. 시간은 초, 거리와 속도는 픽셀 및 초당 픽셀 기준입니다.
    public const int Width = 1600, Height = 1200;        // 창고 크기
    public const int RoundSeconds = 180;                  // 한 판의 제한 시간
    public const int InitialHealth = 5;                   // 플레이어 시작 체력
    public const int InitialLitter = 50;                  // 시작 시 바닥의 쓰레기 수
    public const int TargetCleanPercent = 80;             // 승리에 필요한 청소율
    public const int MaxRobots = 6;                       // 동시에 나올 수 있는 최대 로봇 수
    public const float RobotSpawnInterval = 5;            // 새 로봇 등장 여부를 확인하는 간격
    const int MaxLitter = 80;                            // 이 수 이상이면 로봇이 쓰레기 생성을 쉽니다.
    const float PlayerSpeed = 220;
    const float PickupInterval = .15f;                   // 쓰레기 수집 간격
    const float PlayerShotInterval = .3f;
    const float PlayerShotSpeed = 500;
    const float PlayerShotRange = 450;
    const float RobotDropInterval = 10;
    public const float ShotRange = 510;                  // 사격형 로봇의 탄환 사거리
    const float RobotShotSpeed = 280;
    public const float DashSpeed = 365;
    public const float DashDuration = .55f;
    const float RangedWarningTime = .9f;                 // 조준선 표시 후 발사까지
    const float DashWarningTime = .7f;                   // 경로 표시 후 돌진까지
    const float RangedCooldown = 2.6f;
    const float DashCooldown = 2.8f;
  
    // 화면 상태는 GameMain도 읽습니다. 로봇 공격 상태는 개체마다 따로 관리합니다.
    public enum Phase { Title, Playing, Paused, Won, Lost }
    public sealed class Trash(Vector2 position, int kind)
    {
        public Vector2 Position = position;
        public readonly int Kind = kind;
    }
    public enum RobotAction { Patrol, Warning, Dashing, Recovering }
    public enum RobotType { Basic, Charger, Ranged }

    public sealed class Robot(Vector2 position, RobotType type = RobotType.Basic)
    {
        public Vector2 Position = position, Aim;
        public readonly RobotType Type = type;
        public int Health = 3;
        public float Drop = RobotDropInterval, Flash, Arrival, AttackCooldown = 2, ActionTime;
        public RobotAction Action;
    }
    public sealed class EnemyShot(Vector2 position, Vector2 direction)
    {
        public Vector2 Position = position;
        public readonly Vector2 Direction = direction;
        public float Distance;
    }
    public sealed class Bullet(Vector2 position, Vector2 direction)
    {
        public Vector2 Position = position;
        public readonly Vector2 Direction = direction;
        public float Distance;
    }
    public sealed class Effect(Vector2 position, string kind, float life = .35f, RobotType robotType = RobotType.Basic)
    {
        public readonly Vector2 Position = position;
        public readonly string Kind = kind;
        public readonly float Duration = life;
        public readonly RobotType BrokenRobotType = robotType; // 파괴 효과에서 원래 로봇의 모양과 색을 고릅니다.
        public float Life = life;
    }
    public readonly record struct Box(float X, float Y, float W, float H);
    public readonly List<Trash> Litter = [];
    public readonly List<Robot> Robots = [];
    public readonly List<Bullet> Bullets = [];
    public readonly List<EnemyShot> EnemyShots = [];
    public readonly List<Effect> Effects = [];
    public readonly List<Box> Obstacles = [new(400, 340, 96, 96), new(1080, 300, 96, 96), new(780, 760, 96, 96), new(300, 880, 64, 64), new(1220, 920, 64, 64)];
    public Phase State = Phase.Title;
    public Vector2 Player, Velocity, Facing = Vector2.UnitY;
    public int Health, Ammo, Destroyed;
    public float TimeLeft, Invincible, ShootCooldown, SuckCooldown, EmptyFlash, Walk;
    public bool Suction;
    public float SpawnCountdown = RobotSpawnInterval;

    // 날아가는 플레이어 탄환도 쓰레기로 셉니다. 적 탄환은 청소율에 영향을 주지 않습니다.
    public float Clean => Math.Clamp((InitialLitter - Litter.Count - Bullets.Count) * 100f / InitialLitter, 0, 100);
    public event Action<string>? Sound; // 재생할 효과음의 파일 이름을 GameMain에 전달합니다.
    private Random random = new(731);
    // 추가 등장 순서입니다. 기본형을 두 번 넣어 특수 공격 사이에 여유를 둡니다.
    static readonly RobotType[] SpawnOrder = [RobotType.Basic, RobotType.Charger, RobotType.Basic, RobotType.Ranged];
    int nextRobotType;
    public GameWorld()
    {
        Reset();
        State = Phase.Title;
    }

    // 시작과 재시작은 같은 초기 배치와 상태를 사용합니다.
    public void Reset()
    {
        random = new(731); // 같은 시드로 시작하므로 재시작할 때 쓰레기 배치가 같습니다.
        Player = new(210, 210);
        Velocity = Vector2.Zero;
        Facing = Vector2.UnitY;
        Health = InitialHealth;
        Ammo = Destroyed = 0;
        TimeLeft = RoundSeconds;
        SpawnCountdown = RobotSpawnInterval;
        nextRobotType = 0;
        Invincible = ShootCooldown = SuckCooldown = EmptyFlash = Walk = 0;
        Suction = false;

        Litter.Clear();
        Robots.Clear();
        Bullets.Clear();
        EnemyShots.Clear();
        Effects.Clear();
        Vector2[] startingSpots =
        [
            new(210, 270), new(245, 290), new(180, 310),
            new(280, 330), new(315, 270), new(220, 370)
        ];
        foreach (var position in startingSpots.Take(InitialLitter))
            Litter.Add(new(position, random.Next(6)));
        while (Litter.Count < InitialLitter)
        {
            var p = new Vector2(random.Next(65, Width - 65), random.Next(65, Height - 65));
            if (Free(p, 24) && Litter.All(t => Vector2.Distance(t.Position, p) > 35)) Litter.Add(new(p, random.Next(6)));
        }
        // 시작 로봇 네 대의 배치와 종류입니다.
        Robots.Add(new(new(1250, 180), RobotType.Ranged));
        Robots.Add(new(new(1380, 1030), RobotType.Basic));
        Robots.Add(new(new(620, 1080), RobotType.Basic));
        Robots.Add(new(new(1100, 650), RobotType.Charger));
        State = Phase.Playing;
    }
    // 벽과 장애물을 모두 통과하지 않는 위치인지 확인합니다.
    public bool Free(Vector2 position, float radius)
    {
        const int wall = 32;
        if (position.X < wall + radius || position.X > Width - wall - radius ||
            position.Y < wall + radius || position.Y > Height - wall - radius)
            return false;

        foreach (var box in Obstacles)
        {
            if (position.X + radius > box.X && position.X - radius < box.X + box.W &&
                position.Y + radius > box.Y && position.Y - radius < box.Y + box.H)
                return false;
        }
        return true;
    }
    // 두 지점 사이를 검사해 상자 뒤로 흡입하거나 조준하지 못하게 합니다.
    public bool ClearLine(Vector2 a, Vector2 b)
    {
        int steps = Math.Max(1, (int)MathF.Ceiling(Vector2.Distance(a, b) / 6));
        for (int i = 0; i <= steps; i++) if (!Free(Vector2.Lerp(a, b, (float)i / steps), 2)) return false;
        return true;
    }
    // 가로와 세로를 따로 검사하면 벽을 비스듬히 만났을 때 옆으로 이동할 수 있습니다.
    Vector2 Move(Vector2 p, Vector2 d, float r)
    {
        if (Free(p + new Vector2(d.X, 0), r)) p.X += d.X;
        if (Free(p + new Vector2(0, d.Y), r)) p.Y += d.Y;
        return p;
    }
    public bool InSuction(Vector2 p)
    {
        // 바라보는 방향을 기준으로 앞뒤 거리와 옆 거리를 구합니다.
        var d = p - Player;
        float f = Vector2.Dot(d, Facing);
        return f >= -8 && f <= 112 && MathF.Abs(d.X * Facing.Y - d.Y * Facing.X) < 43 && ClearLine(Player, p);
    }
    public void Tick(float dt, Vector2 movement, bool suck, bool fire)
    {
        if (State != Phase.Playing) return;
        // 긴 프레임을 작은 단계로 나눠 빠른 탄환이 장애물을 건너뛰지 않게 합니다.
        dt = Math.Clamp(dt, 0, .1f);
        int steps = Math.Max(1, (int)MathF.Ceiling(dt * 120));
        for (int s = 0; s < steps && State == Phase.Playing; s++) Step(dt / steps, movement, suck, fire);
    }
    // 한 번의 갱신 순서입니다. 충돌 결과에 따라 마지막에 승패를 판정합니다.
    void Step(float dt, Vector2 movement, bool suck, bool fire)
    {
        TimeLeft = Math.Max(0, TimeLeft - dt);
        Invincible = Math.Max(0, Invincible - dt);
        ShootCooldown -= dt;
        SuckCooldown -= dt;
        EmptyFlash = Math.Max(0, EmptyFlash - dt);

        SpawnCountdown -= dt;
        if (SpawnCountdown <= 0)
        {
            SpawnCountdown = RobotSpawnInterval;
            if (Robots.Count < MaxRobots) SpawnRobot();
        }

        // 대각선 이동도 같은 속도가 되도록 입력 벡터 길이를 보정합니다.
        if (movement.LengthSquared() > 1) movement = Vector2.Normalize(movement);
        Velocity = Vector2.Lerp(Velocity, movement * PlayerSpeed, 1 - MathF.Exp(-20 * dt));
        Player = Move(Player, Velocity * dt, 17);
        Walk += Velocity.Length() * dt / 15;

        // J와 K를 같이 누르면 발사를 우선합니다.
        Suction = suck && !fire;
        if (fire && ShootCooldown <= 0) FirePlayerShot();
        if (Suction) CollectTrash(dt);

        UpdatePlayerShots(dt);
        UpdateRobots(dt);
        UpdateEnemyShots(dt);

        for (int i = Effects.Count - 1; i >= 0; i--)
        {
            Effects[i].Life -= dt;
            if (Effects[i].Life <= 0) Effects.RemoveAt(i);
        }

        if (Health <= 0) Finish(Phase.Lost);
        else if (Clean >= TargetCleanPercent) Finish(Phase.Won);
        else if (TimeLeft <= 0) Finish(Phase.Lost);
    }

    // 발사 대기시간을 먼저 적용해 탄약이 없을 때도 알림이 연속 재생되지 않게 합니다.
    void FirePlayerShot()
    {
        ShootCooldown = PlayerShotInterval;
        if (Ammo == 0)
        {
            EmptyFlash = .3f;
            Sound?.Invoke("warning");
            return;
        }

        Ammo--;
        Bullets.Add(new(Player, Facing));
        Sound?.Invoke("shoot");
    }

    // 범위 안의 쓰레기를 노즐 쪽으로 당기고 가장 가까운 것 한 개를 탄약으로 바꿉니다.
    void CollectTrash(float dt)
    {
        foreach (var trash in Litter)
        {
            if (InSuction(trash.Position))
                trash.Position = Vector2.Lerp(trash.Position, Player + Facing * 19, 1 - MathF.Exp(-8 * dt));
        }

        if (SuckCooldown > 0) return;
        Trash? nearest = null;
        float nearestDistance = 48 * 48;
        foreach (var trash in Litter)
        {
            float distance = Vector2.DistanceSquared(trash.Position, Player);
            if (distance >= nearestDistance || !InSuction(trash.Position)) continue;
            nearest = trash;
            nearestDistance = distance;
        }
        if (nearest is null) return;

        Effects.Add(new(nearest.Position, "pickup"));
        Litter.Remove(nearest);
        Ammo++;
        SuckCooldown = PickupInterval;
        Sound?.Invoke("pickup");
    }

    // 탄환은 발사 순서대로 처리합니다. 빗나가면 마지막 위치에 쓰레기로 남습니다.
    void UpdatePlayerShots(float dt)
    {
        foreach (var shot in Bullets.ToArray())
        {
            var next = shot.Position + shot.Direction * PlayerShotSpeed * dt;
            shot.Distance += PlayerShotSpeed * dt;
            if (!Free(next, 9) || shot.Distance >= PlayerShotRange)
            {
                Litter.Add(new(shot.Position, random.Next(6)));
                Bullets.Remove(shot);
                continue;
            }

            shot.Position = next;
            var hit = Robots.FirstOrDefault(robot => Vector2.Distance(robot.Position, shot.Position) < 31);
            if (hit is null) continue;

            Bullets.Remove(shot);
            hit.Health--;
            hit.Flash = .2f;

            if (hit.Health == 0)
            {
                Robots.Remove(hit);
                Destroyed++;
                Effects.Add(new(hit.Position, "broken", .85f, hit.Type));
                Sound?.Invoke("robot_break");
            }
            else
            {
                Effects.Add(new(hit.Position, "hit"));
                Sound?.Invoke("robot_hit");
            }
        }
    }

    // 등장 예고가 끝난 로봇만 움직이고, 쓰레기를 떨어뜨리고, 접촉 피해를 줍니다.
    void UpdateRobots(float dt)
    {
        foreach (var robot in Robots)
        {
            if (robot.Arrival > 0)
            {
                robot.Arrival = Math.Max(0, robot.Arrival - dt);
                continue;
            }

            UpdateRobotAttack(robot, dt);
            robot.Drop -= dt;
            if (robot.Drop <= 0)
            {
                robot.Drop = RobotDropInterval;
                if (Litter.Count < MaxLitter) DropRobotTrash(robot.Position);
            }
            if (Vector2.DistanceSquared(Player, robot.Position) < 37 * 37) DamagePlayer();
        }
    }

    void DropRobotTrash(Vector2 position)
    {
        for (int attempt = 0; attempt < 12; attempt++)
        {
            var spot = position + new Vector2(random.Next(-48, 49), random.Next(-48, 49));
            if (!Free(spot, 12)) continue;

            Litter.Add(new(spot, random.Next(6)));
            return;
        }
    }

    // 공격 예고선을 그릴 때 벽이나 상자에 막히는 위치까지만 표시합니다.
    public Vector2 AttackEnd(Vector2 start, Vector2 direction, float distance, float radius)
    {
        float travelled = 0;
        while (travelled < distance)
        {
            float next = Math.Min(travelled + 3, distance);
            if (!Free(start + direction * next, radius)) break;
            travelled = next;
        }
        return start + direction * travelled;
    }

    // 접근 → 조준·돌진 예고 → 공격 → 회복 순으로 행동합니다.
    void UpdateRobotAttack(Robot robot, float dt)
    {
        robot.Flash = Math.Max(0, robot.Flash - dt);

        // 기본형은 공격 예고나 탄환 없이 플레이어를 쫓아갑니다.
        if (robot.Type == RobotType.Basic)
        {
            var toPlayer = Player - robot.Position;
            if (toPlayer.LengthSquared() > 1)
                robot.Position = Move(robot.Position, Vector2.Normalize(toPlayer) * 90 * dt, 20);
            return;
        }

        bool ranged = robot.Type == RobotType.Ranged;
        robot.ActionTime -= dt;

        switch (robot.Action)
        {
            case RobotAction.Warning:
                if (robot.ActionTime > 0) return;
                if (ranged)
                {
                    EnemyShots.Add(new(robot.Position, robot.Aim));
                    Sound?.Invoke("shoot");
                    Recover(robot, .7f);
                }
                else
                {
                    robot.Action = RobotAction.Dashing;
                    robot.ActionTime = DashDuration;
                    Sound?.Invoke("vacuum_start");
                }
                return;

            case RobotAction.Dashing:
                var next = robot.Position + robot.Aim * DashSpeed * dt;
                if (!Free(next, 20))
                {
                    Effects.Add(new(robot.Position, "hit"));
                    Sound?.Invoke("robot_hit");
                    Recover(robot, 1.25f);
                }
                else
                {
                    robot.Position = next;
                    if (robot.ActionTime <= 0) Recover(robot, .65f);
                }
                return;

            case RobotAction.Recovering:
                if (robot.ActionTime <= 0) robot.Action = RobotAction.Patrol;
                return;
        }

        robot.AttackCooldown -= dt;
        var offset = Player - robot.Position;
        float distance = offset.Length();
        if (distance < 1) return;
        var direction = offset / distance;
        bool visible = distance <= (ranged ? 410 : 210) && ClearLine(robot.Position, Player);
        if (visible && robot.AttackCooldown <= 0 && distance >= 65)
        {
            robot.Aim = direction;
            robot.Action = RobotAction.Warning;
            robot.ActionTime = ranged ? RangedWarningTime : DashWarningTime;
            Sound?.Invoke("robot_attack_warning");
            return;
        }
        if (ranged && visible)
        {
            // 사격형은 플레이어가 가까이 오면 물러나고 적당한 거리에서 멈춥니다.
            if (distance < 170) robot.Position = Move(robot.Position, -direction * 78 * dt, 20);
            if (distance <= 310) return;
        }
        robot.Position = Move(robot.Position, direction * (ranged ? 78 : 90) * dt, 20);
    }

    static void Recover(Robot robot, float duration)
    {
        robot.Action = RobotAction.Recovering;
        robot.ActionTime = duration;
        robot.AttackCooldown = robot.Type == RobotType.Ranged ? RangedCooldown : DashCooldown;
    }

    // 적 탄환은 벽이나 상자에 닿으면 사라집니다. 역순으로 돌며 안전하게 제거합니다.
    void UpdateEnemyShots(float dt)
    {
        for (int i = EnemyShots.Count - 1; i >= 0; i--)
        {
            var shot = EnemyShots[i];
            float step = Math.Min(RobotShotSpeed * dt, ShotRange - shot.Distance);
            var next = shot.Position + shot.Direction * step;
            if (!Free(next, 7))
            {
                EnemyShots.RemoveAt(i);
                continue;
            }
            shot.Position = next;
            shot.Distance += step;
            if (Vector2.DistanceSquared(Player, next) < 23 * 23)
            {
                DamagePlayer();
                EnemyShots.RemoveAt(i);
            }
            else if (shot.Distance >= ShotRange) EnemyShots.RemoveAt(i);
        }
    }

    // 접촉과 탄환이 같은 무적 시간을 공유해 한꺼번에 피해를 받지 않습니다.
    void DamagePlayer()
    {
        if (Invincible > 0) return;
        Health--;
        Invincible = 1;
        Effects.Add(new(Player, "hit"));
        Sound?.Invoke("robot_hit");
    }

    void SpawnRobot()
    {
        // 창고 가장자리에서 플레이어와 장애물에 너무 가깝지 않은 위치를 찾습니다.
        for (int i = 0; i < 40; i++)
        {
            var p = random.Next(4) switch
            {
                0 => new Vector2(80, random.Next(80, Height - 80)),
                1 => new Vector2(Width - 80, random.Next(80, Height - 80)),
                2 => new Vector2(random.Next(80, Width - 80), 80),
                _ => new Vector2(random.Next(80, Width - 80), Height - 80)
            };
            if (!Free(p, 30) || Vector2.Distance(p, Player) < 420 || Robots.Any(r => Vector2.Distance(r.Position, p) < 70)) continue;
            Robots.Add(new(p, SpawnOrder[nextRobotType]) { Arrival = .8f });
            nextRobotType = (nextRobotType + 1) % SpawnOrder.Length;
            Effects.Add(new(p, "arrival", .8f));
            Sound?.Invoke("robot_arrival_warning");
            return;
        }
    }
    void Finish(Phase phase)
    {
        State = phase;
        Suction = false;
        Sound?.Invoke(phase == Phase.Won ? "success" : "failure");
    }
}
