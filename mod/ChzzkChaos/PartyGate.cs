using System.Collections.Generic;

namespace ChzzkChaos
{
    /// <summary>
    /// 합방에서 파티 후원 하나가 참가자 모두의 채널에 뜰 때, 한 번만 통과시킨다 (호스트가 판정).
    /// 같은 사람이 같은 내용으로 연달아 후원하면 한 채널에 여러 번 뜨므로, 그건 각각 다른 후원으로 센다.
    /// </summary>
    internal sealed class PartyGate
    {
        private sealed class Seen
        {
            public string Key;
            public float At;
            public readonly HashSet<int> Sources = new HashSet<int>();
        }

        private readonly float window;
        private readonly List<Seen> seen = new List<Seen>();

        public PartyGate(float windowSeconds) { window = windowSeconds; }

        // 채널마다 금액이 다르게 올 수도 있어서 금액은 비교하지 않는다.
        public static string KeyOf(string user, string text) => (user ?? "") + "\n" + (text ?? "").Trim();

        /// <summary>source 의 채널에 뜬 후원을 처음 보는 것이면 true.</summary>
        public bool Claim(string key, int source, float now)
        {
            seen.RemoveAll(s => now - s.At > window);
            foreach (var s in seen)
                if (s.Key == key && s.Sources.Add(source)) return false;
            var fresh = new Seen { Key = key, At = now };
            fresh.Sources.Add(source);
            seen.Add(fresh);
            return true;
        }
    }
}
