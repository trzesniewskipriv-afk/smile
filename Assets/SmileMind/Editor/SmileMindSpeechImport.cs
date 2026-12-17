// Import settings for the robots' voice files (Assets/SmileMind/Resources/SmileMindSpeech/voiceN_M.ogg).
// Unity asks this script whenever one of those files is imported, so they always get the right settings without
// anybody clicking through the Inspector: kept compressed in memory (a few MB instead of hundreds), loaded in the
// background so the game doesn't hitch at start, and never resampled (the index counts in samples).
using UnityEditor;
using UnityEngine;

namespace SmileMind.EditorTools
{
    public class SmileMindSpeechImport : AssetPostprocessor
    {
        const string Folder = "Assets/SmileMind/Resources/SmileMindSpeech/";

        void OnPreprocessAudio()
        {
            if (!assetPath.StartsWith(Folder, System.StringComparison.OrdinalIgnoreCase)) return;
            var importer = (AudioImporter)assetImporter;
            importer.forceToMono = false;          // the files are mono already; "force to mono" would also change the volume
            importer.loadInBackground = true;
            importer.ambisonic = false;
            AudioImporterSampleSettings st = importer.defaultSampleSettings;
            st.loadType = AudioClipLoadType.CompressedInMemory;
            st.compressionFormat = AudioCompressionFormat.Vorbis;
            st.quality = 0.55f;
            st.sampleRateSetting = AudioSampleRateSetting.PreserveSampleRate;
            st.preloadAudioData = true;
            importer.defaultSampleSettings = st;
        }
    }
}
