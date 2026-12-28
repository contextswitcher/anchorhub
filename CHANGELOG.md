# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Calendar Versioning](https://calver.org/) with the scheme `YYYY-0M-0D`.

## [2026-12-27] - 2026-12-27

### Added

- `ankd onenote-notebooks` lists the notebooks that are open in OneNote, and `ankd onenote-todos` the paragraphs with a checkbox (the tag *To Do*) in the notebooks it is given, each with a link to it. Both only read.

[2026-12-27]: https://github.com/contextswitcher/anchorhub/compare/v2026-12-19...v2026-12-27

## [2026-12-19] - 2026-12-19

### Added

- Optional linkding adapter: the popup shows whether the page is bookmarked in your linkding instance, with a link to the bookmark or to add it. Enable it and enter the instance URL and API token in the settings.

## [2026-12-17] - 2026-12-17

### Added

- OneNote's section tabs show the ContextSwitcher icon when a task or category links to the section or one of its pages, faded when all of these tasks are done. A tab without it has no task yet. The notebooks stay unchanged. Needs the latest ContextSwitcher, which runs the new `ankd onenote-tab-icons`.

[2026-12-19]: https://github.com/contextswitcher/anchorhub/compare/v2026-12-17...v2026-12-19
[2026-12-17]: https://github.com/contextswitcher/anchorhub/compare/v2026-12-15...v2026-12-17

## [2026-12-15] - 2026-12-15

### Added

- Below *Copy Link* in the context menu of a folder in classic Outlook, *Context: …* names the ContextSwitcher task or category that holds the folder's link and selects it there on a click; *No context* says that there is none. Restart Outlook once after installing.
- Folders whose link a ContextSwitcher task or category holds have a gray-blue icon in the folder pane of classic Outlook, except default folders such as the Inbox, where Outlook allows none.
- *Copy Link* in the context menu of an appointment in classic Outlook's calendar; with several items selected, *Copy Link* copies one link per line, for mails too.
- `ankd outlook-appointments` tells what linked appointments are, and `ankd outlook-appointments-delete` moves them to *Deleted Items*; it refuses meetings with others and recurring series. ContextSwitcher uses both when a task is deleted.

### Fixed

- Installing while Outlook runs updates the Outlook add-in too, taking effect at Outlook's next start; before, the old one stayed until an installation with Outlook closed.

[2026-12-15]: https://github.com/contextswitcher/anchorhub/compare/v2026-12-11...v2026-12-15

## [2026-12-11] - 2026-12-11

### Added

- *Copy Link* in the context menu of a folder in classic Outlook puts an `anchor://outlook/folder/…` link on the clipboard, for ContextSwitcher tasks; clicking it shows the folder in Outlook. Restart Outlook once after installing.
- The popup shows the koppter tasks that hold the page's URL, in the task itself or in its note, and *Show in koppter* opens koppter on that task.

[2026-12-11]: https://github.com/contextswitcher/anchorhub/compare/v2026-12-08...v2026-12-11

## [2026-12-08] - 2026-12-08

### Added

- *Copy Link* in the context menu of a mail in classic Outlook puts an `anchor://outlook/message/…` link to the mail on the clipboard, for ContextSwitcher tasks or notes; clicking such a link opens the mail in Outlook. The installers register the Outlook add-in and the `anchor:` link type for the current user; restart Outlook once after installing.

## [2026-12-04] - 2026-12-04

### Fixed

- `ankd outlook-backlinks-sync` really writes the ⚓ line; it reported success, but Outlook dropped the line and later runs skipped the appointment.
- All `ankd outlook-*` commands work again; they failed with "The filename or extension is too long" before reaching Outlook.

## [2026-12-03] - 2026-12-03

### Added

- `ankd outlook-backlinks-sync` links Outlook appointments back to the OneNote pages and ContextSwitcher tasks that mention them, with a ⚓ line at the top of the body; meetings you organize are never changed and get a private, free mirror appointment with the links instead, so attendees never see them.

[2026-12-08]: https://github.com/contextswitcher/anchorhub/compare/v2026-12-04...v2026-12-08
[2026-12-04]: https://github.com/contextswitcher/anchorhub/compare/v2026-12-03...v2026-12-04
[2026-12-03]: https://github.com/contextswitcher/anchorhub/compare/v2026-11-25...v2026-12-03

## [2026-11-25] - 2026-11-25

### Added

- `ankd version` prints the version of the build and the commands it accepts as one JSON line, so that koppter can tell whether this AnchorHub has the commands it needs; the release binaries carry their release date as version.
- `ankd onenote-backlinks-sync` keeps links back to the ContextSwitcher and koppter tasks that link to a OneNote page in a block beside the title of that page, one row per application with its icon: done tasks are struck through, and the link of a deleted task or category disappears.

### Changed

- Building AnchorHub needs the .NET 10 SDK; the Windows installers install it via winget if missing.

### Fixed

- `just install` no longer warns that System.Data.OleDb does not support the target framework.

[2026-11-25]: https://github.com/contextswitcher/anchorhub/compare/v2026-11-19...v2026-11-25

## [2026-11-19] - 2026-11-19

### Added

- `ankd outlook-sideline <link> on|off` adds or removes the Outlook category `Sideline` on an appointment (for a series: on the whole series), which koppter reads as "show, but plan as free".

### Changed

- `ankd outlook-busy` also prints the subject, the EntryID, whether the item is recurring, whether it has the `Sideline` category, and the color of its first category for each item.

[2026-11-19]: https://github.com/contextswitcher/anchorhub/compare/v2026-11-18...v2026-11-19

## [2026-11-18] - 2026-11-18

### Added

- `ankd outlook-todos` prints the open flagged mails and Outlook tasks of the To-Do List of all accounts as one JSON line, and `ankd outlook-complete <link>` marks such an item done.
- `ankd outlook-blocks-sync` mirrors the time blocks that koppter plans into an Outlook calendar as tentative, private appointments (request as JSON on stdin), `ankd outlook-blocks-clear` removes them again, and `ankd outlook-busy` lists the busy times of a calendar; only items with both the `koppter` category and a `KoppterBlockId` property are ever deleted.

### Changed

- Blog pages (hosts such as `blog.jetbrains.com`, `blogs.oracle.com`, `*.blogspot.com`, `*.wordpress.com`, `*.medium.com`, `*.substack.com`, `*.ghost.io` or `*.hashnode.dev`) no longer list every OneNote page that mentions the blog as a "same site" match.
- `ankd outlook-open <link>` finds the item in all accounts when the link names no store.
- The installers say why the JabRef fulltext provider is disabled (fetching full texts moves to the JabRef browser-extension plugin) and how to build it in again.

[2026-11-18]: https://github.com/contextswitcher/anchorhub/compare/v2026-11-17...v2026-11-18

## [2026-11-17] - 2026-11-17

### Added

- Outlook adapter for classic desktop Outlook: `ankd outlook-capture` prints the selected or open item with an `anchor://outlook/message/…` link, and `ankd outlook-open <link>` opens that item again.
- Daily releases: each release on GitHub carries its section of this changelog and the `ankd` daemon for Windows, Linux and macOS.
- `just run-loop` (alias `just loop`), as in ContextSwitcher: keeps the installed `ankd` at the newest commit by pulling, installing and waiting for the next commit.

### Fixed

- Reinstalling on Windows while the browser has `ankd` running no longer fails on the locked file: the installer stops it, and the extension reconnects to the new one.

[2026-11-17]: https://github.com/contextswitcher/anchorhub/releases/tag/v2026-11-17
