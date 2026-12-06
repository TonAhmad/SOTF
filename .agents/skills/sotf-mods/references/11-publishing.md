# 11. Publishing on sotf-mods.com

[sotf-mods.com](https://sotf-mods.com/) is the community hub for RedLoader mods. Players download mods from there. A mod has a **listing** (name, description, images, tags) and **versions** (zip + changelog).

## API key

- The API key comes from your sotf-mods.com account *(the exact page was not documented here; look in your account/studio settings)*.
- Keep it in the environment variable `SOTF_API_KEY`. **Never print it, log it, pass it on a command line, or commit it.** The scripts read it from the environment (on Windows also from the user's registry environment) and send it only in the `Authorization` header.
- `401` means the key is invalid or revoked: ask the owner for a new one. Don't retry.

## Before any upload

- [ ] Release build with `DebugType none` ([02](02-project-setup.md#release-packaging)); `strings MyMod.dll | grep -i users` finds nothing.
- [ ] `manifest.json`: new `version` (SemVer), `loaderVersion` `0.8.6`, correct `platform`, `id` unchanged.
- [ ] Zip layout:

```
MyMod.zip
  Mods/MyMod.dll
  Mods/MyMod/manifest.json
  Mods/MyMod/<data files, if any>
```

- [ ] No pdb, no interop or Harmony dlls, no dev mods, no test files in the zip.
- [ ] Tested as in [09](09-testing.md#release-checklist), including multiplayer if you claim it.
- [ ] README and changelog written for players.

## New listing vs update

| Situation | Script |
|---|---|
| A version of a mod that already has a listing | `python scripts/publish-version.py <modId> ReleaseBuild/MyMod.zip changelog-1.2.0.md` |
| A brand new mod | `python scripts/publish-new.py listing.json` (draft + preflight), then `--submit` or `submit <draftId>` |

Both scripts use `https://sotf-mods.com/api/v2` with the Python standard library only.

**Version update** (`publish-version.py`): uploads the zip (`/uploads`, polls until the upload is ready), then `POST /studio/mods/{modId}/versions` with the upload id and the changelog markdown, and prints the listing's latest version so you can confirm it.

**New listing** (`publish-new.py`): driven by a JSON file ([`scripts/listing.example.json`](../scripts/listing.example.json)):

| Field | Notes |
|---|---|
| `zip`, `version`, `changelog` | first version |
| `slug`, `name`, `short` | URL slug, display name, one or two sentences (mention multiplayer) |
| `readme` | becomes the description. The script strips the H1 title and image lines (the site shows name and gallery separately) |
| `category` | observed values: `gameplay`, `ui-hud` |
| `tags` | observed: `crafting`, `structures`, `co-op`, `inventory`, `localization` |
| `license` | e.g. `mit` |
| `multiplayerRole` | observed: `all_players` (every player needs it), `client_side` |
| `dedicatedServer` | observed: `"unknown"` or `null` |
| `images` | `[[path, alt], ...]`, the **first image is the thumbnail** |

It creates a draft, prints the site's **preflight** checks, and only submits with `--submit` (or later with `submit <draftId>`). Read the preflight before submitting. New listings may go through review before they are public.

Only the owner of a listing should create or change it. An agent should create drafts and upload versions only when the owner asked for it, and report the result.

## Editing a listing through the API

The full API is described at `https://sotf-mods.com/api/v2/openapi.json`. Things learned using it:

| Task | Call | Notes |
|---|---|---|
| Valid tags | `GET /tags` | there is no "vehicles" tag; pick from the list |
| Short description | field `shortDescription` | 200 characters at most |
| Source link | field `sourceUrl` | clears the preflight's "no source" warning |
| Change a draft | `PATCH /drafts/{id}` | **replaces the whole `data`**: always send the complete body, never a partial one |
| Change a published listing's text | `PATCH /studio/mods/{id}` | partial: send only the fields you change (`shortDescription`, `descriptionMd`, `tagSlugs`, ...) |
| Change a published listing's images | `PUT /studio/mods/{id}/media` | `{thumbnailMediaId, gallery: [{mediaId, alt, position}]}`. New images: upload with purpose `image` and use `upload.mediaId`. Existing images: the id is in each gallery URL (`/media/<uuid>/`). Images you leave out are removed |
| Translations | `/studio/mods/{id}/translations` | an API key may lack the scope (403); then edit them on the site |

When a feature leaves the mod, take its photos and text out of the README, the description and the gallery in the same release.

## Rate limits

- `429` comes with `Retry-After` (seconds); the scripts wait and retry.
- Observed: about **4 uploads per day**; after that the wait was ~17.5 hours. Batch your fixes, don't publish every small change. A failed upload still counts.

## Changelog

Written for players, in English, short, one bullet per change, newest version only:

```markdown
- Compost bins now show how full they are.
- Fixed: clients could not open the bin in multiplayer.
- Fixed a rare crash when placing many beds quickly.
```

No class names, no internal refactors, no "updated code". Template: [`templates/CHANGELOG.template.md`](../templates/CHANGELOG.template.md). Keep one file per version (`changelog-1.2.0.md`) or a `CHANGELOG.md` with all versions in the repo.

## Source repository (optional, recommended)

- Public GitHub repo with the source, README, LICENSE and CHANGELOG. Link it in the manifest `url` or the listing.
- Before the first push: check `git log -p` and every file for API keys, local paths (anything under your Windows user folder), Steam names, emails, saves, logs and screenshots with names. Use a noreply commit identity if the user wants their email private.
- `.gitignore` from [`templates/gitignore.template`](../templates/gitignore.template). Never commit `*.csproj.user`, `ReleaseBuild/`, pdbs or interop dlls.
- GitHub releases are optional; the zip on sotf-mods.com is what players install.
