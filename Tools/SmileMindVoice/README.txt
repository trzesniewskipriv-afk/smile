SmileMind robot voices
======================

The robots in Smile speak real sentences in four robot voices. The sound files live in
Assets/SmileMind/Resources/SmileMindSpeech/ and are MADE BY A SCRIPT, not recorded by hand:

    make_voices.py   reads every sentence from Assets/SmileMind/Runtime/MindVoice.cs,
                     speaks it with Kokoro (a free, natural-sounding neural speech engine,
                     Apache 2.0), adds a LIGHT robot touch (faint buzz + tin-can speaker)
                     and writes the packed sound files + an index for each of the 4 voices.
    lines.txt        a plain list of everything the robots can say (written by the script).

When to run it again
--------------------
Whenever a sentence in MindVoice.cs is changed, added or removed. Until then the robot
simply beeps for a sentence that has no recording, so nothing breaks.

How to run it
-------------
1. Install Python 3 (python.org).
2. Once:   pip install kokoro-onnx numpy scipy soundfile
   Once:   download kokoro-v1.0.onnx and voices-v1.0.bin from
           https://github.com/thewh1teagle/kokoro-onnx/releases/tag/model-files-v1.0
           into Tools/SmileMindVoice/models/   (about 350 MB, not part of the game)
3. From the project folder:   python Tools/SmileMindVoice/make_voices.py
4. Click on the Unity window: it imports the new files by itself.

Or just ask Claude to "regenerate the robot voices".

Changing how the voices sound
-----------------------------
Open make_voices.py and look at the VOICES list near the top: which Kokoro voice, speed,
and the strength of the robot effects (ring = buzz, comb = tin can, echo, chorus).
Bigger numbers = more robot. Run the script again afterwards.
The old, very robotic eSpeak voices (before Dec 15 2026) are kept in the script as
OLD_ESPEAK_VOICES: set VOICES = OLD_ESPEAK_VOICES to make them again (needs
pip install espeakng-loader).

Which robot gets which voice (and its pitch) is decided in
Assets/SmileMind/Runtime/MindSpeech.cs (VoiceByType / PitchByType).

Licences
--------
Kokoro-82M (the speech engine and its voices) is Apache 2.0: free to use in a game.
It is only used as a TOOL here and is not shipped with the game.
eSpeak NG (the old engine, still used by Kokoro to turn words into sounds) is GPL v3,
also only a tool here. The sound files they produce are yours to use.
