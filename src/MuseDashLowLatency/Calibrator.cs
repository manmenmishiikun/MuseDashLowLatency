using System;
using System.Collections.Generic;
using System.Linq;

namespace MuseDashLowLatency
{
    /// <summary>
    /// 実際に出ている音 (ループバック録音) と元の PCM を突き合わせて音量倍率を測る。
    /// </summary>
    internal static class Calibrator
    {
        public const int N = 8192;

        /// <summary>
        /// outp[i] ≈ g * refL[start + i + lag] となる lag を探し、そのときの g と相関を返す。
        /// refStereo は 48k ステレオ (左チャンネルを使う)。範囲外は 0 扱い。
        /// </summary>
        public static (double gain, double corr, int lag) Estimate(float[] outp, float[] refStereo, long start, int lagMin, int lagMax)
        {
            int n = outp.Length;
            long frames = refStereo.Length / 2;
            int span = n + (lagMax - lagMin);
            var r = new float[span];
            for (int k = 0; k < span; k++)
            {
                long f = start + lagMin + k;
                r[k] = (f >= 0 && f < frames) ? refStereo[f * 2] : 0f;
            }
            double oo = 0;
            for (int i = 0; i < n; i++) oo += (double)outp[i] * outp[i];
            if (oo < 1e-10) return (0, 0, 0);

            double bestC = -1, bestG = 0; int bestLag = 0;
            double rr = 0;
            for (int i = 0; i < n; i++) rr += (double)r[i] * r[i];
            for (int L = 0; L + n <= span; L++)
            {
                if (L > 0) rr += (double)r[L + n - 1] * r[L + n - 1] - (double)r[L - 1] * r[L - 1];
                if (rr < 1e-10) continue;
                double or = 0;
                for (int i = 0; i < n; i++) or += (double)outp[i] * r[L + i];
                double c = or / Math.Sqrt(oo * rr);
                if (c > bestC) { bestC = c; bestG = or / rr; bestLag = L + lagMin; }
            }
            return (bestG, bestC, bestLag);
        }

        public static double Median(List<double> v)
        {
            if (v.Count == 0) return double.NaN;
            var s = v.OrderBy(x => x).ToList();
            return s[s.Count / 2];
        }
    }
}
