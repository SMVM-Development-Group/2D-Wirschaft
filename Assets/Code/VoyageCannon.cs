using UnityEngine;
using UnityEngine.UIElements;
using static UnityEngine.Mathf;

public sealed partial class Voyage
{
    Image arrivalTitle;
    readonly Vector4[] holes = new Vector4[3];
    int hits;
    float fired = -10;
    bool inFlight;
    AudioSource cannonVoice, impactVoice;

    void FireAtBrig(Vector2 pixel)
    {
        float age = clock - fired;
        if (inFlight && age >= .46f)
        {
            inFlight = false;
            hits++;
            Sound(impactVoice, Resources.Load<AudioClip>(hits == 3 ? "Sound/rubble" : hits == 1 ? "Sound/impactWood_heavy_000" : "Sound/impactWood_heavy_002"), .53f, 1);
        }
        if (hits == 3 && age > 9) hits = 0;
        if (!inFlight && hits < 3 && PointerInput.WasPrimaryPressedThisFrame())
        {
            // Invert the shader's camera sway and the brig's local roll.
            Vector2 p = new Vector2(800,450) + (pixel - new Vector2(800,450) - drift
                - new Vector2(6*Sin(clock*.15f),4*Cos(clock*.23f))) / 1.035f;
            Vector2 local = (p - new Vector2(770+145*Sin(clock*.035f)+drift.x,669+10*Sin(clock*.08f))) / 247;
            local.y -= .009f*Sin(clock*1.9f);
            float a = .024f*Sin(clock*1.6f);
            Vector2 q = new Vector2(local.x*Cos(a)+local.y*Sin(a),local.y*Cos(a)-local.x*Sin(a));
            var uv = new Vector2(q.x+.5f,.08f-q.y);
            if (uv.x>=0 && uv.x<=1 && uv.y>=0 && uv.y<=1 && art["brig"].GetPixelBilinear(uv.x,uv.y).a>.12f)
            {
                if (!cannonVoice) { cannonVoice=AddVoice(); impactVoice=AddVoice(); }
                holes[hits]=q;
                fired=clock;
                age=0;
                inFlight=true;
                Sound(cannonVoice, Resources.Load<AudioClip>("Sound/cannon"), .47f, 1);
            }
        }
        stage.SetVectorArray("_Holes",holes);
        stage.SetVector("_Shot",new Vector4(hits,age,inFlight?1:0,hits==3?Ease((age-.46f)/6.7f):0));
    }
}
