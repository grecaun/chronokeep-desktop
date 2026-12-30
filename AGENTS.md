# Instructions for AI agents

These are the rules for changing this repository with an AI agent. If the person you're working for tells you
something different, do what they say.

Chronokeep is the desktop program that times races. It's a .NET program built with Avalonia, and has to work on
Windows, macOS and Linux. People use it live at races, often without internet, so losing reads or showing wrong results
is the worst thing it can do.

## Before you change anything

- Only change what was asked for. If you find something else that's wrong, say so instead of fixing it.
- Treat a reported bug as one example. Fix the one you were asked about, then look for the same mistake elsewhere and
  say where it is.
- A question isn't a request for a change. Answer it, and leave the code alone.
- Ask before choosing how something should work for the user when the request doesn't say. Decide small details
  yourself, and mention them at the end.
- Look for an existing helper, page or test that does something close, and follow it.

## When you're asked to find bugs

However it's worded, being asked to look for bugs means: go through the codebase again looking for bugs, find them but go
over them with the person who asked and propose fixes, and write tests as necessary to verify bugs.

- Don't fix anything until they say which ones to fix.
- Write those tests in a copy of the project, so this one isn't changed.
- For each bug, say what happens, when, and how you'd fix it. Say which ones a test showed and which are only from reading
  the code.

## Needs a plan and permission first

Don't add, change or remove any of these without a plan and direct permission:

- **API endpoints:** the built-in web server's addresses, and what's sent to or from the results, remote and
  registration services and the registration app.
- **The database:** tables, columns, indexes, and any query that reads or writes them.

Write a plan that says what would change, why, and what it affects, including older versions and data people already
have. Then wait for a clear yes to that plan. Being asked for a feature or a fix that would need one of these isn't
permission. If you're partway through something and find it needs one, stop and ask.

## Never do these unless you're asked to

- Commit, push, tag, or make a branch or pull request. Being asked once covers that one time only. Leave finished work
  uncommitted, and don't offer to commit it.
- Release or deploy anything, or change the workflows that do.
- Add, remove or update a package.
- Change or delete real data, or use a live server or database for testing. Work on a copy.
- Stop programs you didn't start.
- Reformat code you aren't changing.

Never put passwords, keys, tokens, or real people's names and details in code, tests, commits or logs. Never weaken
or delete a test just to make it pass.

## Finding your way around

| Folder | What's in it |
|---|---|
| `Chronokeep/UI` | Windows and pages (`.axaml` with its `.axaml.cs`) |
| `Chronokeep/Timing` | Reader connections and working out results |
| `Chronokeep/Database`, `Chronokeep/MemStore` | The SQLite database, and the copy kept in memory that the program uses |
| `Chronokeep/Network` | The built-in web server, and connections to the results, remote and registration services |
| `Chronokeep/IO` | Imports, exports, printing and the built-in web pages |
| `Chronokeep/Objects` | Events, participants, reads, results and what's sent to the APIs |
| `Chronokeep/help` | The help pages and changelog |
| `Chronokeep.test` | Tests |

## Organizing files

- Put a file with others like it, following the folders above and the names already used there. Don't start a new folder
  when an existing one fits.
- Keep files small enough to understand. When one is getting long, look for functions that belong together and move them
  to a helper file named for what they do. Don't split a file only because of its length, or make a new file for one
  small function that fits in an existing one.
- Moving code and changing what it does are separate jobs. Don't mix them, and only move existing code when it's part of
  what you were asked to do.
- If you think something would be better organized another way, or isn't consistent, suggest it instead of moving it.
- `SqLiteInterface` and `MemStore` have a file for each subject, such as participants. Put new methods in the one that
  fits.
- A folder's namespace matches its path. Windows and pages go under `UI`, with work that doesn't need a window kept out
  of them so it can be tested without one.

## Building and testing

```sh
dotnet build Chronokeep.sln
dotnet test Chronokeep.test --filter "FullyQualifiedName~ResultsOutputTests"   # some of the tests
dotnet test Chronokeep.test                                                    # all of them, which is slow
```

- The build has no warnings. Keep it that way.
- When you use a filter, check that the number of tests that ran makes sense. A mistyped one can run none.
- Every fix gets a test that fails without the fix, and new features get tests too. Run all the tests before saying
  you're finished.
- Tests of windows and pages use `UiTestBase` and `[AvaloniaFact]`. Tests must not need the internet, a reader, or a
  real Chronokeep database.

## Rules for this project

- **Database changes**, once the plan is approved: raise the version in the database code, and add an upgrade step to
  `Chronokeep/Database/SQLite/Update.cs` as well as the table in `Setup.cs`. Never change an upgrade step that's been
  released. Update `MemStore` to match, and test upgrading from the version before.
- **Event files:** when an event gets something new to save, think about whether saving and importing an event should
  include it. Alarms are left out on purpose.
- **HTML templates:** each `.tt` file in `Chronokeep/IO/HtmlTemplates` makes the `.cs` file with the same name. Change
  the `.tt`, then run `dotnet build Chronokeep -t:GenerateTemplates`.
- **Talking to other programs:** the results API, registration app and portal are updated separately, so an older
  version may be on the other end. Don't rename or remove what's sent between them without asking.
- Don't edit generated files by hand. Change what they're made from. That's the templates' `.cs` files and Bootstrap's
  files.
- **Help pages:** update the page in `Chronokeep/help` when what it describes changes.

### Changelog

`Chronokeep/help/changelog.html` is the changelog. The version being worked on is at the top.

- Add an entry for every fix or change that users would notice, without being asked. Leave out tests and code cleanup.
- Keep entries short, in plain words, like "Fixed an issue where...". Add to an existing entry if one fits.
- Only list a fix if the last release had the bug. Problems with a feature that hasn't been released yet aren't fixes to
  users.
- If git already has a tag for the version at the top, that version is out. Ask what the next one is, and add a new
  section for it.

## Code style

- Write code that's easy to read and easy to test. Shorter is better, but not when it takes a trick that's hard to
  follow.
- Give a piece of code that does one job its own function when it could be used again, tested by itself, or would be
  easier to update there. Look for an existing one first.
- Keep names short, but clear enough that someone checking the code doesn't have to guess what they are. `bib` and
  `startSeconds` are good. `x2` and `participantBibNumberFromDatabase` aren't.
- Putting the constant first in comparisons is preferred, but not required:
  `if (Constants.Timing.LOCATION_FINISH == result.LocationId)`. Don't change existing comparisons just for this.
- When a function builds up an answer, set one `output` variable to a default, fill it in, and return it at the end.
  Returning early from a check at the top is fine.
- Keep nesting shallow. Check for problems first and return early, or move a deep block into its own function.
- Keep comments simple. Say what a function is for and explain hard parts, but don't describe every line.
- Comments describe the code as it is now, not what it used to do or why it was changed.
- Don't silently ignore errors. Log them or tell the user. If ignoring one is on purpose, say why in a short comment.
- Files use Unix line endings (LF), which `.gitattributes` sets. If a file has the wrong ones, change the whole file.
  Keep a byte order mark if a file has one.
- Use the type's name instead of `var`. Put braces on their own lines, and use them even for one line.
- Use `[]` for collections and `new()` when the type is already given.
- Constants are `UPPER_SNAKE_CASE`.
- Log with `Log.D("Namespace.Class", "Message.")`, or `Log.E` for errors. Messages are sentences that end in a period.
- New C# files start with the same license notice as the others.
- Tests can be written in whatever style is clearest.

## Committing

- When you're asked to commit, commit on `main`. Check that it's up to date with the server first, and only include the
  work you were asked to commit.

## Naming versions

- Releases are `v2.0.0`. Betas are `v2.0.0-beta.1` and release candidates are `v2.0.0-rc.1`, in lowercase, counting up
  from 1. The version is the one they'll become.
- The tag is the version, and the program compares them in that order: betas, release candidates, then the release.

## When you're done

- If a change makes something in this file wrong, fix it here too. Don't add details that go stale, such as versions and
  counts.
- Say what changed, what you tested, and what you didn't or couldn't test. If a test fails, say so.
- Say when a change needs something else to happen before people have it, such as a deploy or a change to another
  Chronokeep project.
