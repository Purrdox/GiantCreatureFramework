using System;
using UnityEngine;

namespace GiantCreatureFramework
{
    public enum GiantEntryFlightPhase { Approach, Maneuver, Circle, Dive, Landing }

    /// <summary>Frozen entry path. Coordinates are world X, visual altitude, ground Z; no map or camera reads while sampling.</summary>
    public sealed class GiantEntryTrajectory
    {
        public const float CometDiveStart = .86f;
        public const float CometLandingStart = .95f;
        private readonly struct Key
        {
            public readonly float Time;
            public readonly Vector3 Position, Velocity;
            public readonly GiantEntryFlightPhase Phase;
            public Key(float time, Vector3 position, Vector3 velocity, GiantEntryFlightPhase phase)
            { Time = time; Position = position; Velocity = velocity; Phase = phase; }
        }

        public readonly struct Sample
        {
            public readonly Vector2 Ground;
            public readonly float Height, Heading, Bank, Pitch;
            public readonly GiantEntryFlightPhase Phase;
            public Sample(Vector3 position, Vector3 velocity, float bank, GiantEntryFlightPhase phase, float postureWeight)
            {
                Ground = new Vector2(position.x, position.z);
                Height = Mathf.Max(0, position.y);
                // Follow the projected path so the nose leads both turns and the diving streak.
                Heading = Mathf.Repeat(Mathf.Atan2(velocity.x, velocity.z + velocity.y) * Mathf.Rad2Deg, 360);
                Bank = bank;
                Pitch = Mathf.Clamp(Mathf.Atan2(velocity.y, new Vector2(velocity.x, velocity.z).magnitude) * Mathf.Rad2Deg, -48, 22) * postureWeight;
                Phase = phase;
            }
        }

        private readonly Key[] keys;
        private readonly float maxBank;

        /// <param name="center">Frozen screen center in world XZ, including projected visual altitude.</param>
        public GiantEntryTrajectory(GiantEntryStyle style, Vector2 center, Vector2 landing,
            float halfWidth, float altitude, float direction)
        {
            float r = Mathf.Max(12, halfWidth), h = Mathf.Max(2, altitude), side = direction < 0 ? -1 : 1;
            Vector3 P(float x, float screenZ, float height) => new Vector3(center.x + x * side, height, center.y + screenZ - height);
            Vector3 V(float x, float screenZ, float height = 0) => new Vector3(x * side, height, screenZ - height);
            Vector3 land = new Vector3(landing.x, 0, landing.y);
            if (style == GiantEntryStyle.SupersonicComet)
            {
                maxBank = 32;
                float orbit = r * .43f, angularSpeed = 2 * Mathf.PI / .38f;
                float orbitSpeed = orbit * angularSpeed;
                keys = new[] {
                    new Key(0, P(-r, -.14f*r, .78f*h), V(12*r, 0), GiantEntryFlightPhase.Approach),
                    new Key(.14f, P(r, -.10f*r, .85f*h), V(0, 7*r, h), GiantEntryFlightPhase.Maneuver),
                    new Key(.27f, P(-.70f*r, .16f*r, h), V(-3*r, -4*r), GiantEntryFlightPhase.Maneuver),
                    new Key(.34f, P(0, -orbit, h), V(orbitSpeed, 0), GiantEntryFlightPhase.Circle),
                    new Key(.435f, P(orbit, 0, h), V(0, orbitSpeed), GiantEntryFlightPhase.Circle),
                    new Key(.53f, P(0, orbit, h), V(-orbitSpeed, 0), GiantEntryFlightPhase.Circle),
                    new Key(.625f, P(-orbit, 0, h), V(0, -orbitSpeed), GiantEntryFlightPhase.Circle),
                    new Key(.72f, P(0, -orbit, h), V(orbitSpeed, 0), GiantEntryFlightPhase.Maneuver),
                    new Key(.80f, P(r, .80f*r, 1.25f*h), V(-7*r, 0), GiantEntryFlightPhase.Maneuver),
                    new Key(CometDiveStart, P(.40f*r, .65f*r, 1.25f*h), (land-P(.40f*r,.65f*r,1.25f*h))*5f, GiantEntryFlightPhase.Dive),
                    new Key(CometLandingStart, land + new Vector3(3*side, 1.8f, 2), new Vector3(-108*side,-64.8f,-72), GiantEntryFlightPhase.Landing),
                    new Key(1, land, Vector3.zero, GiantEntryFlightPhase.Landing)
                };
            }
            else if (style == GiantEntryStyle.FlybyReturn)
            {
                maxBank = 22;
                float turnRadius = r * .22f;
                float turnSpeed = turnRadius * Mathf.PI / .22f;
                keys = new[] {
                    new Key(0, P(-r, 0, h), V(2*r/.42f,0), GiantEntryFlightPhase.Approach),
                    new Key(.42f, P(r, 0, h), V(turnSpeed,0), GiantEntryFlightPhase.Maneuver),
                    new Key(.53f, P(r+turnRadius,turnRadius,h), V(0,turnSpeed), GiantEntryFlightPhase.Maneuver),
                    new Key(.64f, P(r,turnRadius*2,h), V(-turnSpeed,0), GiantEntryFlightPhase.Approach),
                    new Key(.86f, land+new Vector3(8*side,4.5f,2), new Vector3(-100*side,-40,-24), GiantEntryFlightPhase.Landing),
                    new Key(1,land,Vector3.zero,GiantEntryFlightPhase.Landing)
                };
            }
            else throw new ArgumentOutOfRangeException(nameof(style), style, "This style does not use a choreographed route.");
        }

        public Sample Evaluate(float progress)
        {
            float t = Mathf.Clamp01(progress);
            EvaluateRaw(t, out Vector3 p, out Vector3 v, out GiantEntryFlightPhase phase);
            // Derive the bank from curvature. The same absolute sample gives the same result after loading a save.
            EvaluateRaw(Mathf.Max(0,t-.002f), out _, out Vector3 before, out _);
            EvaluateRaw(Mathf.Min(.9999f,t+.002f), out _, out Vector3 after, out _);
            float a = Mathf.Atan2(before.x,before.z+before.y)*Mathf.Rad2Deg;
            float b = Mathf.Atan2(after.x,after.z+after.y)*Mathf.Rad2Deg;
            float bank = Mathf.Clamp(-Mathf.DeltaAngle(a,b)*5,-maxBank,maxBank);
            float settle = 1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.94f,1,t));
            if (v.sqrMagnitude < .0001f)
                EvaluateRaw(.9999f,out _,out v,out _);
            return new Sample(p,v,bank*settle,phase,settle);
        }

        private void EvaluateRaw(float t, out Vector3 p, out Vector3 v, out GiantEntryFlightPhase phase)
        {
            int i=0;
            while(i<keys.Length-2 && t>=keys[i+1].Time)i++;
            Key a=keys[i], b=keys[i+1]; float dt=b.Time-a.Time, u=Mathf.Clamp01((t-a.Time)/dt);
            float u2=u*u,u3=u2*u;
            p=(2*u3-3*u2+1)*a.Position+(u3-2*u2+u)*dt*a.Velocity+(-2*u3+3*u2)*b.Position+(u3-u2)*dt*b.Velocity;
            v=((6*u2-6*u)*a.Position+(3*u2-4*u+1)*dt*a.Velocity+(-6*u2+6*u)*b.Position+(3*u2-2*u)*dt*b.Velocity)/dt;
            phase=a.Phase;
        }
    }
}
