#include "btmod/quest_tracker_model.h"

#include <iostream>

using namespace btmod::quest_tracker;

namespace
{
int g_failures = 0;

void Expect(bool ok, const std::string& what)
{
    if (ok) return;
    ++g_failures;
    std::cerr << "FAIL: " << what << '\n';
}

void ExpectText(const std::string& actual, const std::string& expected, const std::string& what)
{
    Expect(actual == expected, what + ": got \"" + actual + "\", want \"" + expected + "\"");
}

Objective Of(const std::string& text, int type = kKill, bool achieved = false)
{
    return DescribeGoal({text, type, achieved});
}
}  // namespace

int main()
{
    // Kill goals as the live server words them (captured from the client).
    ExpectText(Of("Goal: Kill 7 forest ettin in Forest Sauvage. 0/7 ").Text(), "Forest ettin slain: 0/7", "plain kill");
    ExpectText(Of("Goal: Eliminate 8 'cythraul' in Llyn Barfog. Their presence must be purged. 0/8 ").Text(),
        "Cythraul slain: 0/8", "quoted name, second sentence");
    ExpectText(Of("Goal: Kill 6 of 'summoned centurion' in 'Black Mtns. South'. 0/6 ").Text(),
        "Summoned centurion slain: 0/6", "kill N of");
    ExpectText(Of("Goal: Dispatch 8 'skeletal legionnaire' in Cornwall to quell the disturbance. 3/8 ").Text(),
        "Skeletal legionnaire slain: 3/8", "dispatch");
    ExpectText(Of("Goal: Clear 7 keltoi novitiate from their camp. 0/7 ").Text(), "Keltoi novitiate slain: 0/7", "clear from");
    ExpectText(Of("Goal: Defeat Heretical Hermit. 0/1 ", kKillNamed).Text(), "Heretical Hermit slain: 0/1", "named");
    ExpectText(Of("Goal: Eliminate 8 moor wolf in Cornwall to create a safe path. 0/8 ").Text(), "Moor wolf slain: 0/8", "in place");

    ExpectText(Of("Goal: Hunt down and kill 7 of the black bear. 0/7 ").Text(), "Black bear slain: 0/7", "hunt down and kill");
    ExpectText(Of("Goal: Track down 5 wild boar. 2/5 ").Text(), "Track down 5 wild boar: 2/5", "unknown verb falls back");

    // Not a kill: the first sentence, quotes gone.
    ExpectText(Of("Goal: Search the ruins of 'Caer Witrin' for the lost journal. 0/1 ", kSearch).Text(),
        "Search the ruins of Caer Witrin for the lost journal: 0/1", "search");
    ExpectText(Of("Goal: Speak to Hugh Gallen. Then return. ", kInteractFinish).Text(), "Speak to Hugh Gallen", "no count");
    Expect(Of("Goal: Speak to Hugh Gallen.", kInteractFinish).finish, "finish goal flagged");
    ExpectText(Of("Kill the wolves (3/5)", kKill).Text(), "Wolves slain: 3/5", "bracket count, Quest Director style");
    ExpectText(Of("Goal: Bring Sam's lantern to the inn. 0/1 ", kInteractDeliver).Text(),
        "Bring Sam's lantern to the inn: 0/1", "apostrophe kept");
    ExpectText(Of("Goal: Kill something that is very far away from here in a very long place name. 0/2 ").Text(),
        "Something slain: 0/2", "stops at 'that'");
    ExpectText(Of("Goal: Gather 3/4 of the pages. 1/3 ", kSearch).Text(), "Gather 3/4 of the pages: 1/3", "only the trailing count");

    // Done states.
    Expect(Of("Goal: Kill 7 forest ettin. 7/7 ").done, "count reached is done");
    Expect(!Of("Goal: Kill 7 forest ettin. 6/7 ").done, "count short is not done");
    Expect(Of("Goal: Speak to Hugh.", kInteract, true).done, "achieved flag is done");

    // Quests.
    {
        Quest quest{1, 15, "Restless Dead of Cornwall", {}, {{"Goal: Dispatch 8 'skeletal legionnaire' in Cornwall. 8/8 ", kKill, false}}};
        const QuestView view = Describe(quest);
        Expect(view.ready, "all goals done -> ready");
        ExpectText(view.name, "Restless Dead of Cornwall", "name kept");
    }
    {
        Quest quest{2, 15, "Two Steps", {}, {{"Goal: Kill 2 wolf. 2/2 ", kKill, false}, {"Goal: Return to Hugh.", kInteractFinish, false}}};
        Expect(Describe(quest).ready, "only the finish goal left -> ready");
    }
    {
        Quest quest{3, 15, "Not Yet", {}, {{"Goal: Kill 2 wolf. 1/2 ", kKill, false}}};
        Expect(!Describe(quest).ready, "count short -> not ready");
    }
    {
        Quest quest{4, 0, "The Lost Ring (Level 12)", "[Step #2]: Speak to Hugh Gallen in Cotswold. He knows more.", {}};
        const QuestView view = Describe(quest);
        ExpectText(view.name, "The Lost Ring", "older name loses its level");
        Expect(view.level == 12, "level read from older name");
        Expect(view.objectives.size() == 1, "older step is one objective");
        if (!view.objectives.empty()) ExpectText(view.objectives[0].Text(), "Speak to Hugh Gallen in Cotswold", "older step text");
    }

    // Wrapping with one unit per character.
    const auto measure = [](const std::string& text) { return static_cast<float>(text.size()); };
    {
        const auto lines = Wrap("Skeletal legionnaire slain: 0/8", 20.0f, measure);
        Expect(lines.size() == 2 && lines[0] == "Skeletal legionnaire" && lines[1] == "slain: 0/8", "wrap at words");
    }
    {
        const auto lines = Wrap("Supercalifragilistic", 8.0f, measure);
        Expect(lines.size() == 3 && lines[0] == "Supercal" && lines[2] == "stic", "long word split");
    }
    Expect(Wrap("", 10.0f, measure).size() == 1, "empty text is one empty line");

    if (g_failures == 0) std::cout << "btmod_quest_tracker_tests passed\n";
    return g_failures == 0 ? 0 : 1;
}
