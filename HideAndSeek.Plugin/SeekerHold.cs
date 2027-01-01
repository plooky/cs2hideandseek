using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;

namespace HideAndSeek.Plugin;

public sealed partial class HideAndSeekPlugin
{
    private readonly Dictionary<ulong, HoldState> held = new();

    private bool ShouldHold(CCSPlayerController player)
    {
        var id = PlayerIdOrZero(player);
        return Enabled && Ready && roster.Contains(id) && currentSeekers.Contains(id) &&
            Profile?.MapCountdown != true && (!round.Live || round.Holding(Server.CurrentTime));
    }

    private void Hold(CCSPlayerController player)
    {
        if (player.PlayerPawn.Value is not { IsValid: true } pawn) return;
        var id = PlayerIdOrZero(player);
        if (held.TryGetValue(id, out var old))
        {
            if (old.Pawn.Raw == player.PlayerPawn.Raw) return;
            old.Restore();
        }
        var state = new HoldState(pawn);
        held[id] = state;
        state.BlockAttacks();
    }

    private void ReleaseAll()
    {
        foreach (var state in held.Values) state.Restore();
        held.Clear();
    }

    private HookResult Protect(CCSPlayerPawn victim, CTakeDamageInfo damage)
    {
        if (held.Count == 0) return HookResult.Continue;
        CBaseEntity? attacker = damage.Attacker.Value;
        if (attacker?.DesignerName == "cs_player_controller")
            attacker = attacker.As<CCSPlayerController>().PlayerPawn.Value;
        if (attacker?.DesignerName != "player")
        {
            var source = damage.Inflictor.Value;
            attacker = source?.DesignerName.EndsWith("_projectile", StringComparison.Ordinal) == true
                ? source.As<CBaseGrenade>().Thrower.Value : source?.OwnerEntity.Value;
        }
        if (attacker?.DesignerName != "player" || attacker.Index == victim.Index)
            return HookResult.Continue; // World, falls and self damage are intentional.
        foreach (var state in held.Values)
        {
            if (state.Pawn.Value?.Index != victim.Index && state.Pawn.Value?.Index != attacker.Index) continue;
            damage.Damage = 0;
            return HookResult.Handled;
        }
        return HookResult.Continue;
    }

    // Serial-checked handles avoid writing to a new pawn after death or disconnect.
    private sealed class HoldState
    {
        public CounterStrikeSharp.API.Modules.Utils.CHandle<CCSPlayerPawn> Pawn { get; }
        private readonly MoveType_t move, actual;
        private readonly float nextAttack;
        private float blockedUntil;
        private readonly Dictionary<uint, (int Primary, int Secondary, int Block)> weapons = new();

        public HoldState(CCSPlayerPawn pawn)
        {
            Pawn = new(pawn.EntityHandle.Raw);
            move = pawn.MoveType;
            actual = pawn.ActualMoveType;
            nextAttack = pawn.WeaponServices?.As<CCSPlayer_WeaponServices>().NextAttack ?? 0;
            pawn.MoveType = pawn.ActualMoveType = MoveType_t.MOVETYPE_NONE;
            Utilities.SetStateChanged(pawn, "CBaseEntity", "m_MoveType");
        }

        public void BlockAttacks()
        {
            if (Pawn.Value is not { IsValid: true, Health: > 0 } pawn) return;
            if (pawn.MoveType != MoveType_t.MOVETYPE_NONE || pawn.ActualMoveType != MoveType_t.MOVETYPE_NONE)
            {
                pawn.MoveType = pawn.ActualMoveType = MoveType_t.MOVETYPE_NONE;
                Utilities.SetStateChanged(pawn, "CBaseEntity", "m_MoveType");
            }
            if (pawn.WeaponServices is not { } services) return;
            var cs = services.As<CCSPlayer_WeaponServices>();
            blockedUntil = Server.CurrentTime + 0.2f;
            cs.NextAttack = blockedUntil;
            if (services.ActiveWeapon.Value is not { IsValid: true } weapon) return;
            var key = weapon.EntityHandle.Raw;
            if (!weapons.TryGetValue(key, out var saved))
                saved = (weapon.NextPrimaryAttackTick, weapon.NextSecondaryAttackTick, 0);
            int until = Server.TickCount + 12;
            weapons[key] = (saved.Primary, saved.Secondary, until);
            weapon.NextPrimaryAttackTick = weapon.NextSecondaryAttackTick = until;
        }

        public void Restore()
        {
            if (Pawn.Value is not { IsValid: true, Health: > 0 } pawn) return;
            if (pawn.MoveType == MoveType_t.MOVETYPE_NONE) pawn.MoveType = move;
            if (pawn.ActualMoveType == MoveType_t.MOVETYPE_NONE) pawn.ActualMoveType = actual;
            Utilities.SetStateChanged(pawn, "CBaseEntity", "m_MoveType");
            if (pawn.WeaponServices is not { } services) return;
            var cs = services.As<CCSPlayer_WeaponServices>();
            if (cs.NextAttack == blockedUntil) cs.NextAttack = nextAttack;
            foreach (var handle in services.MyWeapons)
            {
                if (handle.Value is not { IsValid: true } weapon ||
                    !weapons.TryGetValue(handle.Raw, out var saved)) continue;
                if (weapon.NextPrimaryAttackTick == saved.Block) weapon.NextPrimaryAttackTick = saved.Primary;
                if (weapon.NextSecondaryAttackTick == saved.Block) weapon.NextSecondaryAttackTick = saved.Secondary;
            }
        }
    }
}
