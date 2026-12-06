# 12. Maintenance

## The platform is frozen (for now)

- The game's last content patch was 15 Jan 2025; RedLoader 0.8.6 (Feb 2025) is the last release and the project has been inactive since Mar 2025. Mods built today against 0.8.6 keep working as long as that holds.
- Watch for changes anyway: a Steam update of the game, a new RedLoader release, or Windows updates that break loading (RedLoader issue #48).

### If the game updates

1. RedLoader regenerates the interop dlls in `_RedLoader/Game` on the next start (`update_interop_assemblies = true`). Let it finish.
2. Rebuild every mod against the new dlls. Compile errors show renamed or removed members.
3. Compiling is not enough: re-dump the types you use ([06](06-reverse-engineering.md)) and re-test hooks; inlining can change, so a patch that fired may stop firing (check `CallerCount`, add a log line).
4. Item, recipe and Bolt prefab ids can shift: check the ids you depend on.
5. Publish fixed versions with a changelog that says which game version they fix.

### If RedLoader updates

1. Read its release notes and changelog (0.8.0 was a breaking rewrite).
2. Rebuild against the new `_RedLoader/net6` dlls; re-check the SDK behaviours this skill documents (event timing, the two GC bugs in [05](05-il2cpp-gotchas.md#injected-classes-classinjector), `Packets` routing). Decompile the new SDK with ilspycmd to compare.
3. Raise `loaderVersion` in the manifest only if you need the new version: it is validated, and a higher value makes older loaders refuse your mod.

## Versioning

- SemVer in `manifest.json` (`version`): patch for fixes, minor for features, major when saves or settings change incompatibly.
- Keep the version in one place (the manifest) and use it in the zip name or changelog file if you like.
- Save data carries its own version field; migrate old data on load instead of discarding it.
- Never change an item id, recipe id, prefab id, save name or config key after release. Saves and other players' configs depend on them. Add new ones instead.

## Bug reports

Ask for, in this order:

1. `<GameDir>/_RedLoader/Latest.log` from the session where it happened (it is overwritten on the next start), and `ErrorLog.log` if the game crashed.
2. The mod list (`Mods/` contents) and versions.
3. Single player or multiplayer, host or client, dedicated server?
4. Steps: what they did right before.

Then:

- Search the log for your mod's prefix and for exceptions with your namespace in the stack.
- Reproduce in a test save ([09](09-testing.md)), fix, and add the case to your test checklist.
- "Crashes after a while" without a managed exception: suspect native GC issues ([05](05-il2cpp-gotchas.md#native-crashes)).
- "Client connects and disconnects": unregistered Bolt prefab ids ([07](07-multiplayer.md#clients-receive-entities-while-loading)).
- "Stutters every second": a periodic scan ([08](08-performance.md)).
- "No prompts/HUD at all": the player's GUI option is off (`Gui.Gui` in `SonsGameSettings.cfg`), not your mod.
- Conflicts with another mod: two mods patching the same method, or overlapping ids. Coordinate with the other author; filter your patches tightly.

Users' logs and screenshots can contain their Steam name and paths. Don't paste them into public issues or commits.

## Keeping the public repo clean

Check before every push, not just the first:

```
git grep -nIiE "users[\\/]|api[_-]?key\s*=|bearer [a-z0-9]|[a-z0-9._%+-]+@[a-z0-9-]+\.[a-z]{2,}" -- .
strings ReleaseBuild/*.zip
```

- No local paths in docs, scripts or project files: use `<GameDir>` / `$GAME` and keep `GameDir` in `*.csproj.user` (git-ignored).
- No API keys or tokens anywhere, including old commits. If one was committed, revoke it first, then rewrite history.
- No personal names, emails, Steam names, save files or logs.
- No probe code or dev-only mods in the published tree.
- Release dlls without pdb paths (`DebugType none`).

## Line endings

Keep each file's existing line endings. On Windows, `sed -i` in Git Bash rewrites CRLF files as LF, which shows every line as changed in the diff. Edit with an editor tool or a script that preserves CRLF (for example Python with `newline=''`), and consider a `.gitattributes` that fixes the policy for the repo.

## Retiring a mod

If you stop maintaining a mod, say so on the listing and in the README, keep the last working version downloadable, and keep its save data readable (a later "cleanup" version can remove its objects from saves cleanly instead of leaving broken data).
