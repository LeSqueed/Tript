# Tript build & packaging Makefile.
#
# Targets:
#   all        build the current OS (Debug), the dev loop
#   dev        build + run the app (Debug, --fake-recorder by default for a no-hardware dev session)
#   release    build the current OS in Release
#   linux      publish a framework-dependent Linux build into dist/<config>
#   windows    publish a Windows build with Tript.exe at dist/<config>-win and its runtime under App/
#   linux-package  build the self-contained Linux tarball + .sha256 into dist/<config>-linux
#   desktop    publish the desktop app (Tript.Desktop, shipped as Tript.Shell) into dist/<config>
#   publish-desktop-win  publish the Windows desktop app (Tript.Desktop) into App/ as Tript.Shell.exe
#   launcher-windows   build the native Windows Tript.exe launcher (requires mingw-w64)
#   obs-fetch  download the pinned OBS Studio Windows portable zip into third_party/
#   ffmpeg-fetch  download the pinned, checksum-verified ffmpeg Windows build into third_party/
#   libmpv-fetch  download the pinned, checksum-verified libmpv Windows build (the video player) + its license
#   test       run the .NET test suite + the frontend Vitest suite
#   run        run the assembled binary; prefers the desktop app, falls back to the headless host
#   cut-release  bump the version, commit, tag, and push; triggers .github/workflows/release.yml
#   clean      remove build outputs
#
# Flags (defaults):
#   CONFIG=Debug|Release          build configuration (default Debug)
#   RID=linux-x64|win-x64         runtime identifier (default linux-x64)
#   OBS_VERSION=32.2.2            pinned OBS Studio Windows version
#   SELF_CONTAINED=false          self-contained .NET publish (Windows bundle defaults true)
#   DIST_DIR=dist                 output directory for assembled builds
#   FAKE_RECORDER=true|false      pass --fake-recorder to `run` (default true for dev)
#   TRAINING=true|false           include the model-training feature set (default false)
#   OBS_URL=<url>                 override the OBS zip download URL
#   FFMPEG_TAG / FFMPEG_BUILD / FFMPEG_SHA256   pinned BtbN ffmpeg build bundled on Windows
#   LIBMPV_TAG / LIBMPV_BUILD / LIBMPV_SHA256   pinned shinchiro libmpv build (keep LibMpvTag in Tript.Desktop.csproj in step)
#   LIBMPV_COMMIT / LIBMPV_LICENSE_SHA256 / LIBMPV_COPYRIGHT_SHA256   the mpv commit that build is from, and its license files
#   WIN_LAUNCHER_CC=<compiler>    mingw-w64 C compiler (default x86_64-w64-mingw32-gcc)
#   WIN_LAUNCHER_WINDRES=<tool>   mingw-w64 resource compiler (default x86_64-w64-mingw32-windres)
#   VERSION=<x.y.z-suffix>        cut-release: version to bump to (default: auto-increment)
#   TEST_ARGS=<args>              extra dotnet test arguments (CI passes a TRX logger)
#
# The Linux build is framework-dependent and expects OBS as a system dependency (the app
# discovers it at runtime). The Windows build bundles a pinned OBS Studio portable zip.
# Linux places the frontend beside the host as ./dist. Windows packages place the host and frontend
# under App/ so the package root contains only the user-facing launcher.
#
# The desktop app (desktop/publish-desktop) publishes src/Tript.Desktop, the native Avalonia window
# that runs the app host in-process. It ships as Tript.Shell(.exe), the name of the Photino shell it
# replaced: installed launchers start App\Tript.Shell.exe and installed updaters only accept a
# package that holds it, and the executable name is what gives the app Tript's own registrations
# (Run entry, tray icon, Start Menu shortcut). A development build keeps the name Tript.Desktop.
# Its video player needs libmpv: bundled on Windows, the system's libmpv.so.2 on Linux.

CONFIG ?= Debug
RID ?= linux-x64
OBS_VERSION ?= 32.2.2
SELF_CONTAINED ?= false
DIST_DIR ?= dist
FAKE_RECORDER ?= true
TRAINING ?= false
OBS_URL ?= https://github.com/obsproject/obs-studio/releases/download/$(OBS_VERSION)/OBS-Studio-$(OBS_VERSION)-Windows-x64.zip
# A month-end autobuild: BtbN prunes the daily ones but keeps these, so the pin keeps resolving.
FFMPEG_TAG ?= autobuild-2026-08-31-13-27
FFMPEG_BUILD ?= ffmpeg-n9.0.1-11-ge47273f4d9-win64-gpl-shared-9.0
FFMPEG_SHA256 ?= 00d78694632f17a1de325c639d0acf04a6b3ab8f20ce0a2e5bedd2d5e21e3adb
FFMPEG_URL ?= https://github.com/BtbN/FFmpeg-Builds/releases/download/$(FFMPEG_TAG)/$(FFMPEG_BUILD).zip
LIBMPV_TAG ?= 20261210
LIBMPV_BUILD ?= mpv-dev-x86_64-20261210-git-afd386480c
LIBMPV_SHA256 ?= 9f7cb0c52e4e1297aa5ab2e33fe59273b81646a8d93b9361042d8d4c875d3af5
LIBMPV_URL ?= https://github.com/shinchiro/mpv-winbuild-cmake/releases/download/$(LIBMPV_TAG)/$(LIBMPV_BUILD).7z
LIBMPV_COMMIT ?= afd386480c
LIBMPV_LICENSE_URL ?= https://raw.githubusercontent.com/mpv-player/mpv/$(LIBMPV_COMMIT)
LIBMPV_LICENSE_SHA256 ?= edaef632cbb643e4e7a221717a6c441a4c1a7c918e6e4d56debc3d8739b233f6
LIBMPV_COPYRIGHT_SHA256 ?= bfe9ee4cceabcb8ecbfadf208d04156f73d801e6a57369a5606bb8341e204a23
# The archive is 7z, which bsdtar reads. On Windows that is the system's own tar: Git Bash's GNU tar,
# first on PATH there, does not read 7z. The release builds on Linux with libarchive-tools.
ifeq ($(OS),Windows_NT)
LIBMPV_UNPACK ?= /c/Windows/System32/tar.exe -xf
else
LIBMPV_UNPACK ?= bsdtar -xf
endif

# ---- derived paths ----
WEB_SRC := src/Tript.Web
APP_CS := src/Tript.App
PUBLISH_DIR := $(DIST_DIR)/$(CONFIG)
WIN_PUBLISH_DIR := $(DIST_DIR)/$(CONFIG)-win
WIN_APP_DIR := $(WIN_PUBLISH_DIR)/App
# The shipped name of Tript.Desktop's executable; see the desktop app note above.
SHIPPED_EXE := Tript.Shell
SHELL_BIN := $(PUBLISH_DIR)/$(SHIPPED_EXE)
OBS_ARCHIVE := third_party/obs-studio-$(OBS_VERSION).zip
OBS_DIR := third_party/obs-studio-$(OBS_VERSION)
OBS_EXTRACTED := third_party/obs-studio-$(OBS_VERSION)-x64
FFMPEG_ARCHIVE := third_party/$(FFMPEG_BUILD).zip
FFMPEG_EXTRACTED := third_party/$(FFMPEG_BUILD)
LIBMPV_ARCHIVE := third_party/$(LIBMPV_BUILD).7z
LIBMPV_EXTRACTED := third_party/libmpv-$(LIBMPV_TAG)
WIN_LAUNCHER_CC ?= x86_64-w64-mingw32-gcc
WIN_LAUNCHER_WINDRES ?= x86_64-w64-mingw32-windres

.PHONY: all dev release linux windows obs-fetch ffmpeg-fetch libmpv-fetch restore-windows test test-dotnet test-web test-integration test-all
.PHONY: run clean desktop publish-desktop cut-release
.PHONY: web frontend publish publish-linux publish-windows publish-desktop-win assemble-windows launcher-windows
.PHONY: linux-package

all: linux

# ---- web (frontend) ----
web frontend:
	cd $(WEB_SRC) && npm ci && VITE_TRIPT_TRAINING=$(TRAINING) npm run build

# ---- publish ----
publish: publish-linux

# Linux: framework-dependent publish. OBS is a system dependency; the app discovers it at runtime.
publish-linux: web
	dotnet publish $(APP_CS)/Tript.App.csproj -f net10.0 -c $(CONFIG) -r $(RID) --self-contained $(SELF_CONTAINED) \
		-p:EnableTraining=$(TRAINING) \
		-o $(PUBLISH_DIR)
	# The app host serves the built frontend from ./dist next to the binary.
	mkdir -p $(PUBLISH_DIR)/dist
	cp -r $(WEB_SRC)/dist/* $(PUBLISH_DIR)/dist/

# Windows: self-contained publish + bundled OBS.
publish-windows: restore-windows
	$(MAKE) obs-fetch
	rm -rf $(WIN_PUBLISH_DIR)
	mkdir -p $(WIN_APP_DIR)
	$(MAKE) publish-desktop-win
	$(MAKE) assemble-windows
	$(MAKE) launcher-windows

# ---- windows assembly ----
# The OBS runtime is curated here to match exactly what the app's SafeModules allowlist loads
# (src/Tript.App/Program.cs). The allowlist is the safety net: a module that is not shipped can
# never be loaded, so slimming the bundle cannot change runtime behaviour. Every vendor's encoder
# probe ships, so the bundle is not AMD- or NVIDIA-specific: each machine's probe binary resolves
# next to the app process exe (os_get_executable_path_ptr) and registers only the encoders whose
# hardware is actually present.

# The allowlist, mirrored here (single source of truth is Program.cs; keep them in step).
OBS_MODULES := obs-x264 obs-ffmpeg obs-outputs obs-nvenc obs-qsv11 win-capture image-source win-wasapi

# bin/64bit's libobs + graphics module + the media dlls obs-ffmpeg.dll imports. Qt, the OBS
# frontend (obs64.exe, obs-frontend-api.dll, obs-scripting.dll, lua51.dll) and every PDB are
# dropped; av*/sw* are wildcarded so an OBS bump that renames them still copies.
OBS_BIN_CORE := obs.dll libobs-d3d11.dll libobs-winrt.dll libobs-opengl.dll \
	libx264-164.dll datachannel.dll libcurl.dll librist.dll srt.dll w32-pthreads.dll zlib.dll

assemble-windows: obs-fetch ffmpeg-fetch libmpv-fetch
	# Optional offline fallback. Thin releases download only models for detected games.
	mkdir -p $(WIN_APP_DIR)/data/ocr
	cp -r data/ocr/* $(WIN_APP_DIR)/data/ocr/
	@if [ "$(BUNDLE_MODELS)" = "true" ]; then \
		mkdir -p $(WIN_APP_DIR)/data/models; \
		cp -r data/models/* $(WIN_APP_DIR)/data/models/; \
	fi

	# Curated libobs runtime, mirroring the portable zip layout (bin/64bit + obs-plugins/64bit +
	# data/...) so the app's ObsRuntimeLocator finds it unchanged.
	mkdir -p $(WIN_APP_DIR)/bin/64bit
	for dll in $(OBS_BIN_CORE); do \
		cp $(OBS_EXTRACTED)/bin/64bit/$$dll $(WIN_APP_DIR)/bin/64bit/; done
	cp $(wildcard $(OBS_EXTRACTED)/bin/64bit/av*.dll) $(WIN_APP_DIR)/bin/64bit/
	cp $(wildcard $(OBS_EXTRACTED)/bin/64bit/sw*.dll) $(WIN_APP_DIR)/bin/64bit/

	# The allowlisted module binaries only: browser/CEF, Qt plugins, filters, vst, decklink/aja and
	# the like never load and are not shipped. obs-outputs is the exception among the output
	# plugins: it registers mp4_output, the Hybrid MP4 writer that keeps a recording playable after a
	# crash. Its RTMP/FLV outputs come along but Tript never creates them.
	mkdir -p $(WIN_APP_DIR)/obs-plugins/64bit
	for module in $(OBS_MODULES); do \
		cp $(OBS_EXTRACTED)/obs-plugins/64bit/$$module.dll $(WIN_APP_DIR)/obs-plugins/64bit/; done

	# Module data: only the shipped modules' dirs. win-capture's carries the graphics hooks
	# (graphics-hook*.dll, inject-helper*.exe) game capture needs, so it ships whole; the others
	# are locale/schema and are fine to keep or drop. data/libobs (effects) and data/obs-studio
	# are search roots the locator registers unevaluated, so both ship.
	mkdir -p $(WIN_APP_DIR)/data
	cp -r $(OBS_EXTRACTED)/data/libobs $(WIN_APP_DIR)/data/
	cp -r $(OBS_EXTRACTED)/data/obs-studio $(WIN_APP_DIR)/data/
	mkdir -p $(WIN_APP_DIR)/data/obs-plugins
	for module in $(OBS_MODULES); do \
		cp -r $(OBS_EXTRACTED)/data/obs-plugins/$$module $(WIN_APP_DIR)/data/obs-plugins/ \
			2>/dev/null || true; done
	# win-capture resolves its injection helpers beside the application executable, not from the
	# module data directory. Without these files the source repeatedly reports "init_pipe" failures.
	cp $(OBS_EXTRACTED)/data/obs-plugins/win-capture/graphics-hook*.dll $(WIN_APP_DIR)/
	cp $(OBS_EXTRACTED)/data/obs-plugins/win-capture/inject-helper*.exe $(WIN_APP_DIR)/
	cp $(OBS_EXTRACTED)/data/obs-plugins/win-capture/graphics-hook*.dll $(WIN_APP_DIR)/obs-plugins/64bit/
	cp $(OBS_EXTRACTED)/data/obs-plugins/win-capture/inject-helper*.exe $(WIN_APP_DIR)/obs-plugins/64bit/

	# The subprocess helpers the plugins spawn, resolved from the app process exe path: the muxer
	# (obs-ffmpeg) and the encoder capability probes (obs-amf-test, obs-nvenc-test, obs-qsv-test).
	# Without a probe binary the corresponding hardware encoder ids never register. A missing
	# obs-nvenc-test.exe silently leaves an NVIDIA machine with software-only encoding.
	#
	# A shell glob, not $(wildcard): make caches the directory listings it globs, and obs-fetch
	# creates these files during the same run, so a cached empty result would ship no probes at
	# all. And no "|| true" on either: both failures are silent and neither is survivable. Without
	# the muxer there is no recording; without a probe the machine quietly falls back to software
	# encoding, which is the difference between a playable capture and a slideshow.
	cp $(OBS_EXTRACTED)/bin/64bit/obs-ffmpeg-mux.exe $(WIN_APP_DIR)/
	@probes="$$(ls $(OBS_EXTRACTED)/bin/64bit/obs-*-test.exe 2>/dev/null)"; \
	if [ -z "$$probes" ]; then \
		echo "assemble-windows: no obs-*-test.exe encoder probes in $(OBS_EXTRACTED)/bin/64bit."; \
		echo "  Every hardware encoder would be absent at runtime and recordings would fall back"; \
		echo "  to x264. Refusing to assemble a bundle that silently encodes in software."; \
		exit 1; \
	fi; \
	for probe in $$probes; do \
		echo "  encoder probe: $$(basename $$probe)"; \
		cp "$$probe" $(WIN_APP_DIR)/; \
	done

	# ffmpeg for clips, SDR conversion and thumbnails, found by FfmpegLocator in vendor/ffmpeg. Its av*.dll
	# stay in that folder so they never shadow the different av*.dll libobs loads from bin/64bit.
	mkdir -p $(WIN_APP_DIR)/vendor/ffmpeg
	cp $(FFMPEG_EXTRACTED)/bin/ffmpeg.exe $(FFMPEG_EXTRACTED)/bin/ffprobe.exe $(WIN_APP_DIR)/vendor/ffmpeg/
	cp $(FFMPEG_EXTRACTED)/bin/*.dll $(WIN_APP_DIR)/vendor/ffmpeg/
	cp $(FFMPEG_EXTRACTED)/LICENSE.txt $(WIN_APP_DIR)/vendor/ffmpeg/

	# libmpv for the video player, loaded from beside the executable. Its license travels like ffmpeg's.
	cp $(LIBMPV_EXTRACTED)/libmpv-2.dll $(WIN_APP_DIR)/
	mkdir -p $(WIN_APP_DIR)/vendor/libmpv
	cp $(LIBMPV_EXTRACTED)/LICENSE.GPL $(LIBMPV_EXTRACTED)/Copyright $(WIN_APP_DIR)/vendor/libmpv/

launcher-windows:
	mkdir -p $(WIN_PUBLISH_DIR)/.launcher
	$(WIN_LAUNCHER_WINDRES) -I src/Tript.Web/public -O coff \
		src/Tript.Launcher/launcher.rc $(WIN_PUBLISH_DIR)/.launcher/launcher.res
	$(WIN_LAUNCHER_CC) -O2 -Wall -Wextra -Werror -municode -mwindows -static \
		src/Tript.Launcher/launcher.c $(WIN_PUBLISH_DIR)/.launcher/launcher.res \
		-o $(WIN_PUBLISH_DIR)/Tript.exe -luser32
	rm -rf $(WIN_PUBLISH_DIR)/.launcher

# ---- desktop app (native window) ----
# The apphost finds Tript.Desktop.dll by the name built into it, so renaming the executable is safe.
publish-desktop:
	dotnet publish src/Tript.Desktop/Tript.Desktop.csproj -f net10.0 -c $(CONFIG) -r $(RID) \
		--self-contained $(SELF_CONTAINED) -p:EnableTraining=$(TRAINING) \
		-o $(PUBLISH_DIR)
	mv -f $(PUBLISH_DIR)/Tript.Desktop $(PUBLISH_DIR)/$(SHIPPED_EXE)

# Windows variant: publish the desktop app under App/ so the package root exposes only the native
# Tript.exe launcher. App/dist is not used any more, but updaters up to 1.2.x refuse a package
# without it, so it ships with a note until every install has moved past them.
publish-desktop-win: restore-windows
	dotnet publish src/Tript.Desktop/Tript.Desktop.csproj -f net10.0-windows10.0.19041.0 -c $(CONFIG) -r win-x64 \
		--self-contained true -p:EnableTraining=$(TRAINING) \
		-p:RestoreLockedMode=true -o $(WIN_APP_DIR)
	mv -f $(WIN_APP_DIR)/Tript.Desktop.exe $(WIN_APP_DIR)/$(SHIPPED_EXE).exe
	# SkiaSharp's and HarfBuzzSharp's native symbol files are ~100 MB and nothing reads them.
	rm -f $(WIN_APP_DIR)/Tript.App.exe $(WIN_APP_DIR)/Tript.App.deps.json \
		$(WIN_APP_DIR)/Tript.App.runtimeconfig.json $(WIN_APP_DIR)/lib*.pdb
	mkdir -p $(WIN_APP_DIR)/dist
	cp packaging/windows/dist-README.txt $(WIN_APP_DIR)/dist/README.txt

# Directory.Build.props declares RuntimeIdentifiers=win-x64, so the committed lock files already carry
# the win-x64 graph and any restore reproduces it. These two stay as an explicit pre-publish step: a
# locked publish must fail loudly if the graph is somehow missing rather than quietly restoring it.
restore-windows:
	dotnet restore src/Tript.App/Tript.App.csproj -p:RuntimeIdentifier=win-x64 -p:RestoreForceEvaluate=true --nologo
	dotnet restore src/Tript.Desktop/Tript.Desktop.csproj -p:RuntimeIdentifier=win-x64 -p:RestoreForceEvaluate=true --nologo

desktop: publish-desktop
	@echo "Desktop app built at: $(SHELL_BIN)"
	@echo "Run it with:          make run   (or ./$(SHIPPED_EXE) directly)"

# ---- OBS download ----
obs-fetch: $(OBS_ARCHIVE) $(OBS_EXTRACTED)

$(OBS_ARCHIVE):
	mkdir -p third_party
	curl -L --fail -o $(OBS_ARCHIVE) $(OBS_URL)

$(OBS_EXTRACTED): $(OBS_ARCHIVE)
	rm -rf $(OBS_EXTRACTED)
	mkdir -p $(OBS_EXTRACTED)
	cd $(OBS_EXTRACTED) && unzip -q ../$(notdir $(OBS_ARCHIVE))
	touch $(OBS_EXTRACTED)

# ---- ffmpeg download ----
ffmpeg-fetch: $(FFMPEG_ARCHIVE) $(FFMPEG_EXTRACTED)

$(FFMPEG_ARCHIVE):
	mkdir -p third_party
	curl -L --fail -o $(FFMPEG_ARCHIVE).part $(FFMPEG_URL)
	echo "$(FFMPEG_SHA256)  $(FFMPEG_ARCHIVE).part" | sha256sum -c -
	mv $(FFMPEG_ARCHIVE).part $(FFMPEG_ARCHIVE)

$(FFMPEG_EXTRACTED): $(FFMPEG_ARCHIVE)
	rm -rf $(FFMPEG_EXTRACTED)
	cd third_party && unzip -q $(notdir $(FFMPEG_ARCHIVE))
	touch $(FFMPEG_EXTRACTED)

# ---- libmpv download (Tript.Desktop's video player; Linux uses the distribution's libmpv) ----
libmpv-fetch: $(LIBMPV_ARCHIVE) $(LIBMPV_EXTRACTED) $(LIBMPV_EXTRACTED)/LICENSE.GPL $(LIBMPV_EXTRACTED)/Copyright

$(LIBMPV_ARCHIVE):
	mkdir -p third_party
	curl -L --fail -o $(LIBMPV_ARCHIVE).part $(LIBMPV_URL)
	echo "$(LIBMPV_SHA256)  $(LIBMPV_ARCHIVE).part" | sha256sum -c -
	mv $(LIBMPV_ARCHIVE).part $(LIBMPV_ARCHIVE)

$(LIBMPV_EXTRACTED): $(LIBMPV_ARCHIVE)
	rm -rf $(LIBMPV_EXTRACTED)
	mkdir -p $(LIBMPV_EXTRACTED)
	$(LIBMPV_UNPACK) $(LIBMPV_ARCHIVE) -C $(LIBMPV_EXTRACTED)
	touch $(LIBMPV_EXTRACTED)

# The archive carries no license; mpv's own files from the commit it was built from go with the dll.
$(LIBMPV_EXTRACTED)/LICENSE.GPL: | $(LIBMPV_EXTRACTED)
	curl -L --fail -o $@.part $(LIBMPV_LICENSE_URL)/LICENSE.GPL
	echo "$(LIBMPV_LICENSE_SHA256)  $@.part" | sha256sum -c -
	mv $@.part $@

$(LIBMPV_EXTRACTED)/Copyright: | $(LIBMPV_EXTRACTED)
	curl -L --fail -o $@.part $(LIBMPV_LICENSE_URL)/Copyright
	echo "$(LIBMPV_COPYRIGHT_SHA256)  $@.part" | sha256sum -c -
	mv $@.part $@

# ---- aliases ----
dev: publish-linux
	$(MAKE) run

release:
	@echo "Building the release app (headless host + desktop app)..."
	$(MAKE) CONFIG=Release TRAINING=$(TRAINING) linux publish-desktop
	@echo ""
	@echo "Built the release app at: $(DIST_DIR)/Release/"
	@echo "Run it with:              make run CONFIG=Release   (prefers the native window)"
	@echo "Or run the window directly: ./$(DIST_DIR)/Release/$(SHIPPED_EXE)"
	@echo "The headless host (prints the UI URL) is: ./$(DIST_DIR)/Release/Tript.App"

linux: publish-linux

# ---- linux package ----
# A self-contained tarball: the .NET runtime ships inside, OBS and libmpv stay system dependencies.
# install.sh installs it for the current user and links the system obs-ffmpeg-mux beside the app,
# where libobs looks for it. The headless Tript.App ships too: it is what the package smoke test starts.
PACKAGE_VERSION = $(shell sed -n 's/.*<Version>\(.*\)<\/Version>.*/\1/p' Directory.Build.props)
LINUX_PACKAGE_NAME = Tript-$(PACKAGE_VERSION)-linux-x64
LINUX_PACKAGE_ROOT = $(DIST_DIR)/$(CONFIG)-linux
LINUX_PACKAGE_DIR = $(LINUX_PACKAGE_ROOT)/$(LINUX_PACKAGE_NAME)

linux-package: web
	rm -rf $(LINUX_PACKAGE_ROOT)
	mkdir -p $(LINUX_PACKAGE_DIR)/app
	for project in $(APP_CS)/Tript.App.csproj src/Tript.Desktop/Tript.Desktop.csproj; do \
		dotnet publish $$project -f net10.0 -c $(CONFIG) -r linux-x64 --self-contained true \
			-p:EnableTraining=$(TRAINING) -p:RestoreLockedMode=true -o $(LINUX_PACKAGE_DIR)/app || exit 1; \
	done
	mv -f $(LINUX_PACKAGE_DIR)/app/Tript.Desktop $(LINUX_PACKAGE_DIR)/app/$(SHIPPED_EXE)
	mkdir -p $(LINUX_PACKAGE_DIR)/app/dist
	cp -r $(WEB_SRC)/dist/* $(LINUX_PACKAGE_DIR)/app/dist/
	rm -f $(LINUX_PACKAGE_DIR)/app/obs-ffmpeg-mux $(LINUX_PACKAGE_DIR)/app/*.pdb
	install -m 755 packaging/linux/tript packaging/linux/install.sh $(LINUX_PACKAGE_DIR)/
	install -m 644 packaging/linux/tript.desktop.in $(LINUX_PACKAGE_DIR)/
	cd $(LINUX_PACKAGE_ROOT) && tar -czf $(LINUX_PACKAGE_NAME).tar.gz $(LINUX_PACKAGE_NAME) && \
		sha256sum $(LINUX_PACKAGE_NAME).tar.gz > $(LINUX_PACKAGE_NAME).tar.gz.sha256
	@echo "Linux package: $(LINUX_PACKAGE_ROOT)/$(LINUX_PACKAGE_NAME).tar.gz"

windows: publish-windows

# ---- release tagging ----
# The single command that turns a clean main into a release.yml run: bumps <Version> in
# Directory.Build.props and "version" in package.json, commits, tags, and pushes both.
# Without VERSION=, the trailing numeric segment after the last "." is incremented
# (0.1.0-alpha.1 -> 0.1.0-alpha.2); pass VERSION=x.y.z-suffix explicitly for a major/minor bump
# or to move off a prerelease suffix.
cut-release:
	@branch="$$(git rev-parse --abbrev-ref HEAD)"; \
	if [ "$$branch" != "main" ]; then \
		echo "cut-release: must be run from main (currently on $$branch)." >&2; exit 1; \
	fi
	@if [ -n "$$(git status --porcelain)" ]; then \
		echo "cut-release: working tree is not clean; commit or stash first." >&2; exit 1; \
	fi
	@current="$$(sed -n 's/.*<Version>\(.*\)<\/Version>.*/\1/p' Directory.Build.props)"; \
	if [ -z "$$current" ]; then \
		echo "cut-release: could not read <Version> from Directory.Build.props." >&2; exit 1; \
	fi; \
	if [ -n "$(VERSION)" ]; then \
		next="$(VERSION)"; \
	else \
		base="$${current%.*}"; n="$${current##*.}"; \
		case "$$n" in \
			''|*[!0-9]*) \
				echo "cut-release: can't auto-increment '$$current'; pass VERSION= explicitly." >&2; \
				exit 1;; \
		esac; \
		next="$$base.$$((n + 1))"; \
	fi; \
	echo "Bumping $$current -> $$next"; \
	sed -i "s#<Version>$$current</Version>#<Version>$$next</Version>#" Directory.Build.props; \
	sed -i "s#\"version\": \"$$current\"#\"version\": \"$$next\"#" $(WEB_SRC)/package.json; \
	dotnet restore Tript.slnx -p:RestoreForceEvaluate=true --nologo; \
	git add Directory.Build.props $(WEB_SRC)/package.json; \
	git add -- '*packages.lock.json'; \
	git commit -m "chore: bump version to $$next"; \
	git tag "v$$next"; \
	git push origin main; \
	git push origin "v$$next"

# ---- run ----
# The app host is headless: it prints READY on stdout and serves its UI over HTTP. There is no
# window; the URL is printed on stdout and no browser is opened. Use FAKE_RECORDER=false to record
# with real OBS (needs a display server and a system obs-studio install). `run` prefers the desktop
# app when it has been built (make desktop) and falls back to the headless host otherwise.
run:
	@if [ -x "$(SHELL_BIN)" ]; then \
		echo "Launching the desktop app..."; \
		cd $(PUBLISH_DIR) && ./$(SHIPPED_EXE) $$([ "$(FAKE_RECORDER)" = "true" ] && echo --fake-recorder); \
	else \
		echo "No shell binary at $(SHELL_BIN); falling back to headless host."; \
		cd $(PUBLISH_DIR) && ./Tript.App $$([ "$(FAKE_RECORDER)" = "true" ] && echo --fake-recorder) \
			& echo "Tript is up: open the URL on the host's own READY line above (Ctrl-C to stop)."; \
		echo "The bare http://localhost:8892/ is refused: the UI needs the per-launch key on that line."; \
		wait; \
	fi

# ---- test ----
# `test` is the gate that is meant to be green on any developer machine: the .NET unit suites plus
# the frontend. The OBS integration suite is NOT in it; see `test-integration` below for why.
#
# Both halves always run, and the exit code reflects both. They used to be two recipe lines, which
# meant make stopped at the first failure and the entire frontend suite was silently skipped
# whenever anything on the .NET side failed.
UNIT_TEST_PROJECTS := tests/Tript.App.Tests tests/Tript.Detection.Tests tests/Tript.Media.Tests \
	tests/Tript.Recorder.Tests tests/Tript.Settings.Tests tests/Tript.GameDiscovery.Tests \
	tests/Tript.Desktop.Tests

test:
	@fail=0; \
	$(MAKE) --no-print-directory test-dotnet || fail=1; \
	$(MAKE) --no-print-directory test-web || fail=1; \
	if [ $$fail -ne 0 ]; then echo ""; echo "make test: FAILED"; fi; \
	exit $$fail

# -m:1 serializes the test projects. App.Tests drives a real libobs context (real recordings spawn
# obs-ffmpeg-mux helpers), and running testhosts in parallel trips an intermittent libobs JSON-parse
# crash. Serializing keeps one libobs workload in the process tree at a time.
# A loop rather than one invocation over the solution: it keeps the integration suite out by naming
# what is in, and one failing project no longer hides the results of the ones after it.
test-dotnet:
	@fail=0; \
	for project in $(UNIT_TEST_PROJECTS); do \
		dotnet test $$project -c $(CONFIG) -f net10.0 -p:EnableTraining=$(TRAINING) --nologo -m:1 $(TEST_ARGS) || fail=1; \
	done; \
	exit $$fail

# The typecheck is not optional: vitest strips types rather than checking them, so without this a
# type error passes `make test` and only surfaces at `make web`.
test-web:
	cd $(WEB_SRC) && [ -d node_modules ] || (cd $(WEB_SRC) && npm ci)
	cd $(WEB_SRC) && npx tsc -b --noEmit
	cd $(WEB_SRC) && VITE_TRIPT_TRAINING=$(TRAINING) npx vitest run

# The OBS binding's integration suite. Kept out of `test` because it needs more than a checkout:
# OBS >= 30.1 (the binding P/Invokes entry points absent from earlier builds), a display server, and
# the obs-ffmpeg-mux helper. On a machine that does not have them it fails for reasons that have
# nothing to do with the change under test, which is exactly how a gate stops being read.
test-integration:
	dotnet test tests/Tript.Obs.IntegrationTests -c $(CONFIG) -f net10.0 -p:EnableTraining=$(TRAINING) --nologo -m:1 $(TEST_ARGS)

test-all: test test-integration

# ---- clean ----
clean:
	rm -rf $(DIST_DIR) third_party
	dotnet clean Tript.slnx 2>/dev/null || true
	cd $(WEB_SRC) && rm -rf dist 2>/dev/null || true
