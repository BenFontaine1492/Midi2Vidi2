# Start the GUI in the browser:
#   make startup
#
# Shortcuts for the Midi2Vidi2 command line. Settings are passed as variables, e.g.:
#   make list-tracks MIDI=midiFiles/dragonforce.mid
#   make render MIDI=midiFiles/dragonforce.mid TRACK=1,3
# Leave a variable empty to use the program's own default.

MIDI          ?=
TRACK         ?=
OUT           ?=
BASE_PITCH    ?=
TRANSPOSE     ?= 12
TRACK_TRANSPOSE ?=
SAMPLE_OFFSET ?= 0.06
BPM_OFFSET    ?=
VOLUME        ?=
EXCLUDE       ?=
VIDEO         ?=
TIMESTAMPS    ?=
CHORDS        ?=
BALANCE_CHORDS ?=
HOLD_FRAME    ?=
BAD_APPLE     ?=
BAD_APPLE_VIDEO ?=
ADSR          ?=

# Only options with a value are passed on.
ARGS = $(if $(MIDI),--midi $(MIDI)) \
       $(if $(TRACK),--track $(TRACK)) \
       $(if $(OUT),--out $(OUT)) \
       $(if $(BASE_PITCH),--base-pitch $(BASE_PITCH)) \
       $(if $(TRANSPOSE),--transpose $(TRANSPOSE)) \
       $(if $(TRACK_TRANSPOSE),--track-transpose $(TRACK_TRANSPOSE)) \
       $(if $(SAMPLE_OFFSET),--sample-offset $(SAMPLE_OFFSET)) \
       $(if $(BPM_OFFSET),--bpm-offset $(BPM_OFFSET)) \
       $(if $(VOLUME),--volume $(VOLUME)) \
       $(if $(EXCLUDE),--exclude-notes $(EXCLUDE)) \
       $(if $(VIDEO),--video $(VIDEO)) \
       $(if $(TIMESTAMPS),--timestamps $(TIMESTAMPS)) \
       $(if $(CHORDS),--chords) \
       $(if $(BALANCE_CHORDS),--balance-chords) \
       $(if $(HOLD_FRAME),--hold-frame) \
       $(if $(BAD_APPLE),--bad-apple $(BAD_APPLE_VIDEO)) \
       $(if $(ADSR),--adsr $(ADSR))

.PHONY: help startup build list-tracks render detect clean-cache clean

help:
	@echo Targets:
	@echo   make startup                                   start the GUI in the browser
	@echo   make build                                     compile the project
	@echo   make list-tracks MIDI=midiFiles/song.mid       show the tracks of a MIDI file
	@echo   make render MIDI=midiFiles/song.mid TRACK=1    render one track
	@echo   make render MIDI=midiFiles/song.mid TRACK=1,3  render several tracks as split screen
	@echo   make detect VIDEO=recordings/me.mp4            find the note start times in a recording
	@echo   make clean-cache                               delete the rendered clip cache
	@echo   make clean                                     delete build output and cache
	@echo Variables and their current values:
	@echo   TRACK=$(TRACK)  OUT=$(OUT)  BASE_PITCH=$(BASE_PITCH)  TRANSPOSE=$(TRANSPOSE)  TRACK_TRANSPOSE=$(TRACK_TRANSPOSE)
	@echo   SAMPLE_OFFSET=$(SAMPLE_OFFSET)  BPM_OFFSET=$(BPM_OFFSET)  VOLUME=$(VOLUME)
	@echo   EXCLUDE=$(EXCLUDE)  VIDEO=$(VIDEO)  TIMESTAMPS=$(TIMESTAMPS)  CHORDS=$(CHORDS)  BALANCE_CHORDS=$(BALANCE_CHORDS)  ADSR=$(ADSR)

startup:
	dotnet run -- --gui

build:
	dotnet build

list-tracks:
	dotnet run -- $(if $(MIDI),--midi $(MIDI)) --list-tracks

render:
	dotnet run -- $(strip $(ARGS))

detect:
	dotnet run -- --detect-timestamps $(if $(VIDEO),--video $(VIDEO)) $(if $(OUT),--out $(OUT))

clean-cache:
	powershell -NoProfile -Command "Remove-Item -Recurse -Force .cache -ErrorAction SilentlyContinue; exit 0"

clean: clean-cache
	dotnet clean
