using System.Reflection;

internal static class TypingLayoutRegressionTests {
    internal static void Run() {
        var mapping = new MappingEngine();
        var manual = typeof(MappingEngine).Assembly.GetType("Program", true)
            .GetMethod("ManualKeys", BindingFlags.NonPublic | BindingFlags.Static);
        // Button order: Up, Right, Square, Triangle, Left, Down, Cross, Circle.
        var rows = new Dictionary<Layer, string[]> {
            [Layer.Base] = new[] { "↑", "→", "Tab", "Esc", "←", "↓", "Space", "Enter" },
            [Layer.L1] = new[] { "w", "d", "q", "e", "a", "s", "z", "x" },
            [Layer.R1] = new[] { "o", "p", "j", "i", "n", "m", "k", "l" },
            [Layer.L2] = new[] { "r", "f", "t", "1", "c", "v", "3", "2" },
            [Layer.R2] = new[] { "0", "g", "y", "u", "-", "=", "b", "h" },
            [Layer.R1L1] = new[] { "4", ",", ".", "7", "5", "6", "9", "8" },
            [Layer.R2L2] = new[] { "+", "/", "&", "*", "_", "^", "$", "%" },
            [Layer.R1L2] = new[] { "(", ")", ";", "'", "<", ">", "`", "\\" },
            [Layer.L1R2] = new[] { "[", "]", "!", "?", "{", "}", "@", "#" }
        };
        foreach (var (layer, expected) in rows) {
            var labels = (string[])manual.Invoke(null, new object[] { mapping, layer });
            if (!labels.SequenceEqual(expected))
                throw new Exception($"Unexpected layout for {layer}: {string.Join(" ", labels)}");
        }
        if (!mapping.Lookup(Layer.Reserved, ActionButton.Up).IsNone ||
            !mapping.Lookup((Layer)(-1), ActionButton.Up).IsNone ||
            !mapping.Lookup(Layer.L1, (ActionButton)8).IsNone)
            throw new Exception("Invalid mapping must return an empty stroke.");
    }
}
