using DOL.GS;
using DOL.GS.Effects;

public class EchosSiphonBuffEffect : ECSGameSpellEffect
{
    private ProcECSGameEffect _procEffect;

    public EchosSiphonBuffEffect(GameLiving owner, Spell spell, SpellLine line)
        : base(owner, spell, line)
    {
    }

    public override void OnStartEffect()
    {
        base.OnStartEffect();

        if (Owner is not GamePlayer player)
            return;

        Spell procSpell = LifetapProcProvider.GetOrCreateLifetapProcSpell(player);

        _procEffect = new ProcECSGameEffect(
            owner: player,
            spell: procSpell,
            chance: Spell.Value,                 // reuse buff value if desired
            duration: RemainingTime
        );

        _procEffect.Start(player);
    }

    public override void OnStopEffect()
    {
        _procEffect?.Stop();
        _procEffect = null;

        base.OnStopEffect();
    }
}
