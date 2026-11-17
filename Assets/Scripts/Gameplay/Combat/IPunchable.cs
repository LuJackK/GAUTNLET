using Fragsurf.Movement;

namespace Fragsurf.Combat {

    // Something in the world a punch acts on without it being a player: a pickup claimed by
    // punching it, an objective. Put it on the object that has the collider, or a parent of it.
    // SurfCharacter calls it on the host for every tick the punch's hitbox overlaps the collider,
    // so an implementation that should react once has to remember that it did.
    public interface IPunchable {
        // True when the punch did something.
        bool TryPunch(SurfCharacter attacker);
    }

}
