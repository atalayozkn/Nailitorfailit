using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

// Demo build only: the demo has no tutorial, so the Demo Level opens with these cards instead of the Level 3 intro.
// Single player: LevelIntroPopup shows Intro(). Co-op: MpGuide_MP shows the Together cards followed by GameplayPages.
public static class DemoPopups
{
    public const string IntroId = "demo_intro";

    // Basics a new player needs (they skipped the tutorial and Levels 1-2), then the Level 3 Mixer.
    public static readonly (string title, string body)[] GameplayPages =
    {
        ("Controls",
         "<b>W, A, S, D</b> - move.   <b>Shift</b> - sprint.   <b>Space</b> - jump.\n" +
         "<b>E</b> - interact: pick things up, put them into machines, place and nail tiles.\n\n" +
         "Moving uses <b>stamina</b>. Drink an <b>Energy Drink</b> to refill it."),
        ("Shops and power",
         "Shop stands sell <b>Energy Drinks</b>, <b>Fuel</b> and <b>Pet Food</b>. Walk up to one and press <b>E</b>.\n\n" +
         "Every station runs on its own generator. When its power bar is empty, carry <b>Fuel</b> to it and press <b>E</b>."),
        ("Brick tiles and the Mixer",
         "Some rooms need <b>brick</b> floors. Brick tiles are made in the <b>Mixer</b>.\n\n" +
         "<b>The drum</b> - carry a material to it and press <b>E</b> to put it inside.\n" +
         "<b>The handle</b> - press <b>E</b> to mix what's inside.\n\n" +
         "The recipe is on the <b>board next to the Mixer</b>."),
        ("Watch out!",
         "Cars don't stop for builders. Getting hit knocks you down and costs you time.\n\n" +
         "Collect letters from the <b>mailbox</b> with <b>E</b> for <b>extra time</b>."),
    };

    private static InfoPopupData intro;

    public static InfoPopupData Intro()
    {
        if (intro != null) return intro;

        var pages = new List<(string, string)>
        {
            ("Welcome to the Nail It or Fail It demo!",
             "Build the floor of a house, one tile at a time, before the timer runs out.\n\n" +
             "Every finished room gives you extra time and money."),
        };
        pages.AddRange(GameplayPages);
        return intro = Build(IntroId, pages.ToArray());
    }

    // Pop-up content built in code (no asset needed in the scene).
    public static InfoPopupData Build(string id, params (string title, string body)[] pages)
    {
        var data = ScriptableObject.CreateInstance<InfoPopupData>();
        data.hideFlags = HideFlags.DontSave;

        var list = new List<InfoPopupData.Page>();
        foreach ((string title, string body) in pages) list.Add(new InfoPopupData.Page { title = title, body = body });

        const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(InfoPopupData).GetField("popupId", Private)?.SetValue(data, id);
        typeof(InfoPopupData).GetField("pages", Private)?.SetValue(data, list.ToArray());
        return data;
    }
}
