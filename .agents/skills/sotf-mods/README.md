# sotf-mods-skill

An agent skill for making **Sons of the Forest** mods with **RedLoader** and **SonsSdk**, from an empty folder to a published, maintained mod on [sotf-mods.com](https://sotf-mods.com/).

It is written for AI coding agents (Claude Code and others) but reads fine as a human guide. It covers:

- environment and tools, project setup, build and packaging
- the SonsSdk API and a cookbook of verified game API recipes
- Il2Cpp interop and Harmony traps, finding your way around the game's code
- multiplayer (Photon Bolt), performance
- testing in the real game (test loop, live hot-loading, input simulation, screenshots, multiplayer)
- quality and design, publishing on sotf-mods.com, maintenance
- seven open-source example mods, with a dictionary of the techniques each one uses and links to the methods that implement them

Facts were checked against RedLoader 0.8.6 and the current Steam build of the game, in the running game or in the SDK source. Anything that could not be verified is marked as such.

**New to modding?** Start with [GUIDE.md](GUIDE.md): one document, written for people, that walks through the whole process from installing the loader to publishing and maintaining a mod.

## Install

### Claude Code

Copy (or clone) this repository as a skill folder:

```
git clone https://github.com/ChoqueCastroLD/sotf-mods-skill ~/.claude/skills/sotf-mods
```

or, for one project only, into `<project>/.claude/skills/sotf-mods/`. Claude Code reads `SKILL.md` and loads the skill when a task matches its description (Sons of the Forest, RedLoader, SonsSdk, sotf-mods.com...). You can also ask for it by name.

### Other agents

Point the agent at `SKILL.md` (for example from your `AGENTS.md` or system prompt: "For Sons of the Forest modding, read `sotf-mods/SKILL.md` and the references it links"). The files are plain Markdown with relative links.

## Layout

```
GUIDE.md                 the whole process in one document, for human readers
SKILL.md                 entry point: golden rules, workflow, quality bar, index
references/
  01-prerequisites.md    game, RedLoader, tools
  02-project-setup.md    project, build, references, manifest, packaging
  03-sdk-api.md          SonsSdk API
  04-game-api-cookbook.md  verified gameplay recipes
  05-il2cpp-gotchas.md   interop, Harmony, traps, native crashes
  06-reverse-engineering.md  finding game APIs
  07-multiplayer.md      Bolt, packets, prefabs, saves, dedicated servers
  08-performance.md      costs and patterns
  09-testing.md          testing in the real game
  10-quality-and-design.md
  11-publishing.md       sotf-mods.com
  12-maintenance.md
  13-example-mods.md     technique dictionary of seven open-source mods
templates/               a minimal mod project (csproj, targets, manifest, mod, network event, README/CHANGELOG)
scripts/
  sotf-test.sh           launch/watch/stop tagged test instances (Git Bash)
  winshot.ps1            window screenshot
  TypeDump/              signature dumper for interop dlls (dnlib)
  live/                  live hot-load bridge for experiments (dev only)
  publish-version.py     upload a version to sotf-mods.com
  publish-new.py         create a new listing (draft, preflight, submit)
  listing.example.json
```

## Requirements

Windows, Sons of the Forest (Steam), RedLoader 0.8.6, .NET SDK 6 or newer, Git Bash, Python 3 (standard library only). The publish scripts read the sotf-mods.com API key from the `SOTF_API_KEY` environment variable and never print it.

## Contributing

Corrections and new verified recipes are welcome. Please include how you verified a fact (game build, RedLoader version, how you tested), keep examples free of personal paths and keys, and mark anything unverified.

## License

[MIT](LICENSE). The skill's own templates and scripts are MIT. RedLoader, SonsSdk and the RedLoader.Templates build targets have their own licenses; Sons of the Forest is © Endnight Games. This project is not affiliated with Endnight Games.
