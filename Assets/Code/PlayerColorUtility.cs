using UnityEngine;
using Photon.Pun;

/// <summary>
/// Stable, deterministic team colors indexed by ActorNumber (never shifts when players disconnect!).
/// </summary>
public static class PlayerColorUtility
{
    private static readonly Color[] Palette =
    {
        new Color(0.24f, 0.72f, 1.00f), // Sky Blue
        new Color(0.96f, 0.36f, 0.36f), // Crimson Red
        new Color(0.32f, 0.88f, 0.52f), // Emerald Green
        new Color(1.00f, 0.76f, 0.24f), // Amber Gold
        new Color(0.76f, 0.44f, 0.98f), // Royal Violet
        new Color(1.00f, 0.52f, 0.76f), // Rose Pink
        new Color(0.34f, 0.90f, 0.88f), // Turquoise
        new Color(0.94f, 0.92f, 0.34f)  // Sun Yellow
    };

    public static Color GetColorForActor(int actorNumber, bool isLocalTeam)
    {
        if (actorNumber > 0)
        {
            return Palette[(actorNumber - 1) % Palette.Length];
        }

        if (isLocalTeam && PhotonNetwork.InRoom && PhotonNetwork.LocalPlayer != null)
        {
            int localActor = PhotonNetwork.LocalPlayer.ActorNumber;
            if (localActor > 0) return Palette[(localActor - 1) % Palette.Length];
        }

        return isLocalTeam ? Palette[0] : Palette[1];
    }

    public static string GetHexForActor(int actorNumber, bool isLocalTeam)
    {
        return ColorUtility.ToHtmlStringRGB(GetColorForActor(actorNumber, isLocalTeam));
    }
}
