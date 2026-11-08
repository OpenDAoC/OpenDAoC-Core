// btmod chat: local slash commands and sending lines as if typed.
//
// Install() hooks the client's typed-line function (ChatSubmitLine), so a
// feature can claim a command such as "/sort": the line is handled in the
// client and never reaches the server. Everything else passes through.
#pragma once

#include "btmod/game.h"

#include <functional>
#include <string>

namespace btmod::chat
{
// Called with the text after the command word (trimmed). Game thread.
using CommandHandler = std::function<void(const std::string& arguments)>;

// Hooks the typed-line function. Safe to call more than once.
bool Install(LogFunction log);

// Claims "/name" (case-insensitive, without the slash). Later claims replace
// earlier ones.
void RegisterCommand(const std::string& name, CommandHandler handler);

// Runs a line as the client's own UI does, bypassing local commands. Only
// in the world and on the game thread.
bool Submit(const std::string& line);

// Runs a line through the hook, exactly as if typed in the chat box (local
// commands included). Game thread.
bool SubmitAsTyped(const std::string& line);

// Prints a line in the chat window, client side only (system message colour).
void Print(const std::string& text);
}  // namespace btmod::chat
