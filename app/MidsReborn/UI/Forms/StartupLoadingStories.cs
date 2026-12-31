namespace Mids_Reborn.UI.Forms;

internal static class StartupLoadingStories
{
    // Choose a whole story once per splash screen so its lines always stay together.
    private static readonly string[][] Stories =
    [
        // Rikti mothership raid
        [
            "Assembling a league in the Rikti War Zone…",
            "Infiltrating the Rikti mothership…",
            "Collecting Vanguard merits…"
        ],
        // Nemesis plot
        [
            "Investigating suspicious brass machinery…",
            "Uncovering yet another Nemesis plot…",
            "Questioning whether that was the real Nemesis…"
        ],
        // Classic office mission
        [
            "Entering an abandoned office building…",
            "Searching every floor for the last hostage…",
            "Finding them beside the elevator…"
        ],
        // Task force
        [
            "Assembling a task force…",
            "Waiting for the last hero to arrive…",
            "Starting as soon as someone goes AFK…"
        ],
        // Perez Park
        [
            "Taking a shortcut through Perez Park…",
            "Aggroing half the zone…",
            "Pretending that was part of the plan…"
        ],
        // Circle of Thorns
        [
            "Tracking the Circle of Thorns…",
            "Interrupting another rooftop ritual…",
            "Closing the portal they left behind…"
        ],
        // Hospital run
        [
            "Taking on one more group…",
            "Awakening in the hospital…",
            "Restocking inspirations…"
        ]
    ];

    internal static IReadOnlyList<string> PickRandom() =>
        Array.AsReadOnly(Stories[Random.Shared.Next(Stories.Length)]);
}
