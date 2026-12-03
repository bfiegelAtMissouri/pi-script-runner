#!/bin/sh
# Sets up the speech recognition test (ListeningTests): downloads Vosk's small US English model and records the
# test phrases with espeak-ng, at 16 kHz with half a second of silence around each, as the test expects.
#     sh app/tests/speech/make-test-recordings.sh <folder>
# Then set SCRIPT_RUNNER_TEST_SPEECH_MODEL=<folder>/vosk-model-small-en-us-0.15 and
# SCRIPT_RUNNER_TEST_SPEECH_AUDIO=<folder>/audio. Needs curl, unzip, espeak-ng, and sox.
set -eu
folder="$1"
model="vosk-model-small-en-us-0.15"
mkdir -p "$folder/audio"
if [ ! -f "$folder/$model/conf/model.conf" ]; then
    curl -sSfL -o "$folder/$model.zip" "https://alphacephei.com/vosk/models/$model.zip"
    unzip -q -o "$folder/$model.zip" -d "$folder"
    rm "$folder/$model.zip"
fi
for phrase in "stop" "turn left" "take a picture" "hello there how are you" "go forward"; do
    name=$(echo "$phrase" | tr ' ' _)
    espeak-ng -s 140 -w "$folder/audio/raw_$name.wav" "$phrase"
    sox "$folder/audio/raw_$name.wav" -r 16000 -c 1 -b 16 "$folder/audio/$name.wav" pad 0.5 0.5
    rm "$folder/audio/raw_$name.wav"
done
