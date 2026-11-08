// btmod quest tracker model: turns the client's quest journal records into
// short tracker lines. Portable (no Windows), so it is unit tested.
//
// Reward quests send each goal as "Goal: Kill 7 forest ettin in Forest
// Sauvage. 0/7 " with a goal type; older quests send "Name (Level 12)" and
// "[Step #2]: text". The tracker shows "Forest ettin slain: 0/7".
#pragma once

#include <algorithm>
#include <cctype>
#include <functional>
#include <optional>
#include <string>
#include <vector>

namespace btmod::quest_tracker
{
// DQRQuestGoal.GoalType on the server.
enum GoalType : int
{
    kSearch = 2,
    kKill = 3,
    kInteract = 4,
    kInteractFinish = 5,
    kInteractWhisper = 6,
    kInteractDeliver = 7,
    kKillNamed = 8,
};

struct Goal
{
    std::string text;  // as sent
    int type{};
    bool achieved{};
};

struct Quest
{
    int slot{};  // journal index, 1-24
    int level{};
    std::string name;
    std::string step;  // older quests: "[Step #n]: text"
    std::vector<Goal> goals;
};

// One objective as the tracker shows it.
struct Objective
{
    std::string label;  // "Forest ettin slain"
    int current{-1};  // -1 when the text has no count
    int target{-1};
    bool done{};
    bool finish{};  // "go back to the giver" goal

    std::string Text() const
    {
        return current >= 0 ? label + ": " + std::to_string(current) + "/" + std::to_string(target) : label;
    }
};

namespace detail
{
inline std::string Trim(std::string text)
{
    const auto space = [](unsigned char c) { return std::isspace(c) != 0; };
    while (!text.empty() && space(static_cast<unsigned char>(text.back()))) text.pop_back();
    std::size_t start = 0;
    while (start < text.size() && space(static_cast<unsigned char>(text[start]))) ++start;
    return text.substr(start);
}

inline std::string Lower(std::string text)
{
    for (char& c : text) c = static_cast<char>(std::tolower(static_cast<unsigned char>(c)));
    return text;
}

inline bool StartsWithWord(const std::string& text, const std::string& word)
{
    if (text.size() < word.size() || Lower(text.substr(0, word.size())) != word) return false;
    return text.size() == word.size() || text[word.size()] == ' ';
}

inline bool IsDigits(const std::string& text)
{
    return !text.empty() && std::all_of(text.begin(), text.end(),
        [](unsigned char c) { return std::isdigit(c) != 0; });
}

// Takes a trailing "3/8" or "(3/8)" off text.
inline bool TakeCount(std::string& text, int& current, int& target)
{
    std::string rest = Trim(text);
    bool brackets = false;
    if (!rest.empty() && rest.back() == ')')
    {
        brackets = true;
        rest.pop_back();
    }
    const std::size_t slash = rest.rfind('/');
    if (slash == std::string::npos) return false;
    std::size_t start = slash;
    while (start > 0 && std::isdigit(static_cast<unsigned char>(rest[start - 1])) != 0) --start;
    const std::string left = rest.substr(start, slash - start);
    const std::string right = rest.substr(slash + 1);
    if (!IsDigits(left) || !IsDigits(right) || left.size() > 6 || right.size() > 6) return false;
    std::string before = rest.substr(0, start);
    if (brackets)
    {
        before = Trim(before);
        if (before.empty() || before.back() != '(') return false;
        before.pop_back();
    }
    else if (!before.empty() && before.back() != ' ')
    {
        return false;
    }
    current = std::stoi(left);
    target = std::stoi(right);
    text = Trim(before);
    return true;
}

inline std::string StripPrefix(std::string text, const std::string& prefix)
{
    if (Lower(text.substr(0, prefix.size())) == Lower(prefix)) text = text.substr(prefix.size());
    return Trim(text);
}

// The first sentence, without its full stop.
inline std::string FirstSentence(const std::string& text)
{
    for (std::size_t i = 0; i < text.size(); ++i)
        if ((text[i] == '.' || text[i] == '!' || text[i] == '?') && (i + 1 == text.size() || text[i + 1] == ' '))
            return Trim(text.substr(0, i));
    return Trim(text);
}

inline std::string RemoveQuotes(std::string text)
{
    std::string out;
    for (std::size_t i = 0; i < text.size(); ++i)
    {
        const char c = text[i];
        if (c == '"') continue;
        // A quote that opens or closes a name, not an apostrophe in a word.
        if (c == '\'')
        {
            const bool after_letter = i > 0 && std::isalnum(static_cast<unsigned char>(text[i - 1])) != 0;
            const bool before_letter = i + 1 < text.size() && std::isalnum(static_cast<unsigned char>(text[i + 1])) != 0;
            if (!(after_letter && before_letter)) continue;
        }
        out += c;
    }
    return out;
}

inline std::string Capitalised(std::string text)
{
    if (!text.empty()) text[0] = static_cast<char>(std::toupper(static_cast<unsigned char>(text[0])));
    return text;
}

// "Kill 7 forest ettin in Forest Sauvage" -> "forest ettin".
inline std::optional<std::string> KillTarget(const std::string& sentence)
{
    static const char* const kVerbs[] = {"kill", "slay", "eliminate", "dispatch", "defeat", "clear",
        "destroy", "hunt", "cull", "purge", "vanquish", "exterminate", "slaughter", "banish", "thin",
        "put down", "take down", "strike down", "bring down"};
    // Strips a leading kill verb; false when there is none.
    const auto take_verb = [&](std::string& text) {
        for (const char* verb : kVerbs)
            if (StartsWithWord(text, verb))
            {
                text = Trim(text.substr(std::string(verb).size()));
                return true;
            }
        return false;
    };
    std::string rest = sentence;
    if (!take_verb(rest) || rest.empty()) return std::nullopt;
    // "Hunt down and kill 7 ...": particles and further verbs.
    for (bool more = true; more && !rest.empty();)
    {
        more = take_verb(rest);
        for (const char* particle : {"down", "out", "off", "and", "then"})
            if (StartsWithWord(rest, particle))
            {
                rest = Trim(rest.substr(std::string(particle).size()));
                more = true;
            }
    }
    if (rest.empty()) return std::nullopt;
    // A quoted name wins.
    const std::size_t open = rest.find('\'');
    if (open != std::string::npos && (open == 0 || rest[open - 1] == ' '))
    {
        const std::size_t close = rest.find('\'', open + 1);
        if (close != std::string::npos && close > open + 1) return rest.substr(open + 1, close - open - 1);
    }
    // Skip the count and filler words.
    std::size_t space = rest.find(' ');
    if (IsDigits(rest.substr(0, space))) rest = space == std::string::npos ? std::string() : Trim(rest.substr(space));
    for (const char* filler : {"of the", "of", "the"})
        if (StartsWithWord(rest, filler)) rest = Trim(rest.substr(std::string(filler).size()));
    // Stop at a place or purpose.
    std::size_t end = rest.size();
    for (const char* stop : {" in ", " at ", " from ", " near ", " around ", " to ", " within ", " inside ",
             " on ", " that ", " who ", " which ", " before ", " so ", ","})
    {
        const std::size_t at = Lower(rest).find(stop);
        if (at != std::string::npos && at > 0) end = std::min(end, at);
    }
    rest = RemoveQuotes(Trim(rest.substr(0, end)));
    if (rest.empty() || rest.size() > 40) return std::nullopt;
    return rest;
}
}  // namespace detail

// One goal as the tracker shows it.
inline Objective DescribeGoal(const Goal& goal)
{
    using namespace detail;
    Objective out;
    std::string text = Trim(goal.text);
    text = StripPrefix(text, "Quest Goal:");
    text = StripPrefix(text, "Goal:");
    TakeCount(text, out.current, out.target);
    const std::string sentence = FirstSentence(text);
    std::string label;
    if (goal.type == kKill || goal.type == kKillNamed)
        if (const auto target = KillTarget(sentence)) label = Capitalised(*target) + " slain";
    if (label.empty()) label = Capitalised(RemoveQuotes(sentence));
    if (label.empty()) label = "Objective";
    out.label = label;
    out.finish = goal.type == kInteractFinish;
    out.done = goal.achieved || (out.current >= 0 && out.target > 0 && out.current >= out.target);
    return out;
}

// Older quests: "[Step #2]: Speak to Hugh. 0/3" -> one objective.
inline Objective DescribeStep(const std::string& step)
{
    using namespace detail;
    std::string text = Trim(step);
    if (!text.empty() && text[0] == '[')
    {
        const std::size_t close = text.find("]:");
        if (close != std::string::npos) text = Trim(text.substr(close + 2));
    }
    Objective out;
    TakeCount(text, out.current, out.target);
    out.label = Capitalised(RemoveQuotes(FirstSentence(text)));
    if (out.label.empty()) out.label = "Continue the quest";
    out.done = out.current >= 0 && out.target > 0 && out.current >= out.target;
    return out;
}

// Older quests put the level in the name: "Name (Level 12)".
inline std::string CleanName(const std::string& name, int* level = nullptr)
{
    std::string text = detail::Trim(name);
    const std::size_t at = text.rfind(" (Level ");
    if (at != std::string::npos && !text.empty() && text.back() == ')')
    {
        const std::string digits = text.substr(at + 8, text.size() - at - 9);
        if (detail::IsDigits(digits))
        {
            if (level != nullptr && *level <= 0) *level = std::stoi(digits);
            text = detail::Trim(text.substr(0, at));
        }
    }
    return text;
}

struct QuestView
{
    int slot{};
    int level{};
    std::string name;
    std::vector<Objective> objectives;
    bool ready{};  // every objective done, or only "go back" left
};

inline QuestView Describe(const Quest& quest)
{
    QuestView view;
    view.slot = quest.slot;
    view.level = quest.level;
    view.name = CleanName(quest.name, &view.level);
    for (const Goal& goal : quest.goals) view.objectives.push_back(DescribeGoal(goal));
    if (view.objectives.empty() && !quest.step.empty()) view.objectives.push_back(DescribeStep(quest.step));
    const bool all_done = !view.objectives.empty() &&
        std::all_of(view.objectives.begin(), view.objectives.end(), [](const Objective& o) { return o.done; });
    const bool only_finish = !view.objectives.empty() &&
        std::all_of(view.objectives.begin(), view.objectives.end(),
            [](const Objective& o) { return o.done || o.finish; });
    view.ready = all_done || only_finish;
    return view;
}

// Greedy word wrap; a word wider than the line is split by characters.
inline std::vector<std::string> Wrap(const std::string& text, float width,
    const std::function<float(const std::string&)>& measure)
{
    std::vector<std::string> lines;
    std::string line;
    std::size_t at = 0;
    while (at < text.size())
    {
        std::size_t end = text.find(' ', at);
        if (end == std::string::npos) end = text.size();
        std::string word = text.substr(at, end - at);
        at = end + 1;
        if (word.empty()) continue;
        const std::string joined = line.empty() ? word : line + " " + word;
        if (measure(joined) <= width)
        {
            line = joined;
            continue;
        }
        if (!line.empty()) lines.push_back(line);
        line.clear();
        while (!word.empty() && measure(word) > width)
        {
            std::size_t fit = 1;
            while (fit < word.size() && measure(word.substr(0, fit + 1)) <= width) ++fit;
            lines.push_back(word.substr(0, fit));
            word = word.substr(fit);
        }
        line = word;
    }
    if (!line.empty()) lines.push_back(line);
    if (lines.empty()) lines.emplace_back();
    return lines;
}
}  // namespace btmod::quest_tracker
