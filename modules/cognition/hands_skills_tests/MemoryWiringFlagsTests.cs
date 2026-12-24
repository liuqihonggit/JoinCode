namespace Core.Tests.Skills;

[Collection("EnvFlags")]
public sealed class MemoryWiringFlagsTests {
    [Fact]
    public void EnvOverride_TogglesEachMemoryWiringSwitch() {
        var saved = new Dictionary<string, string?> {
            ["master"] = Environment.GetEnvironmentVariable("JCC_MEMORY_WIRING"),
            ["post"] = Environment.GetEnvironmentVariable("JCC_MEMORY_WIRING_POST_SAMPLING"),
            ["extract"] = Environment.GetEnvironmentVariable("JCC_MEMORY_WIRING_EXTRACT_META"),
            ["command"] = Environment.GetEnvironmentVariable("JCC_MEMORY_WIRING_MEMORY_COMMAND"),
            ["dream"] = Environment.GetEnvironmentVariable("JCC_MEMORY_WIRING_DREAM_PERSIST"),
            ["remember"] = Environment.GetEnvironmentVariable("JCC_MEMORY_WIRING_REMEMBER_SKILL"),
            ["topic"] = Environment.GetEnvironmentVariable("JCC_META_MEMORY_TOPIC_LAYERS")
        };
        try {
            Environment.SetEnvironmentVariable("JCC_MEMORY_WIRING", "0");
            Environment.SetEnvironmentVariable("JCC_MEMORY_WIRING_POST_SAMPLING", "0");
            Environment.SetEnvironmentVariable("JCC_MEMORY_WIRING_EXTRACT_META", "0");
            Environment.SetEnvironmentVariable("JCC_MEMORY_WIRING_MEMORY_COMMAND", "0");
            Environment.SetEnvironmentVariable("JCC_MEMORY_WIRING_DREAM_PERSIST", "0");
            Environment.SetEnvironmentVariable("JCC_MEMORY_WIRING_REMEMBER_SKILL", "0");
            Environment.SetEnvironmentVariable("JCC_META_MEMORY_TOPIC_LAYERS", "0");
            JoinCode.Abstractions.Configuration.FeatureFlags.JccFeatureFlags.MemoryWiringEnabled.Should().BeFalse();
            JoinCode.Abstractions.Configuration.FeatureFlags.JccFeatureFlags.MemoryWiringPostSamplingEnabled.Should().BeFalse();
            JoinCode.Abstractions.Configuration.FeatureFlags.JccFeatureFlags.MemoryWiringExtractMetaEnabled.Should().BeFalse();
            JoinCode.Abstractions.Configuration.FeatureFlags.JccFeatureFlags.MemoryWiringMemoryCommandEnabled.Should().BeFalse();
            JoinCode.Abstractions.Configuration.FeatureFlags.JccFeatureFlags.MemoryWiringDreamPersistEnabled.Should().BeFalse();
            JoinCode.Abstractions.Configuration.FeatureFlags.JccFeatureFlags.MemoryWiringRememberSkillEnabled.Should().BeFalse();
            JoinCode.Abstractions.Configuration.FeatureFlags.JccFeatureFlags.MetaMemoryTopicLayersEnabled.Should().BeFalse();
        } finally {
            Environment.SetEnvironmentVariable("JCC_MEMORY_WIRING", saved["master"]);
            Environment.SetEnvironmentVariable("JCC_MEMORY_WIRING_POST_SAMPLING", saved["post"]);
            Environment.SetEnvironmentVariable("JCC_MEMORY_WIRING_EXTRACT_META", saved["extract"]);
            Environment.SetEnvironmentVariable("JCC_MEMORY_WIRING_MEMORY_COMMAND", saved["command"]);
            Environment.SetEnvironmentVariable("JCC_MEMORY_WIRING_DREAM_PERSIST", saved["dream"]);
            Environment.SetEnvironmentVariable("JCC_MEMORY_WIRING_REMEMBER_SKILL", saved["remember"]);
            Environment.SetEnvironmentVariable("JCC_META_MEMORY_TOPIC_LAYERS", saved["topic"]);
        }
    }
}