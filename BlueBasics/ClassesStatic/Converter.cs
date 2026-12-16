// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

namespace BlueBasics.ClassesStatic;

public static class Converter {

    #region Methods

    public static Bitmap? Base64ToBitmap(string base64) {
        try {
            return BytesToBitmap(Convert.FromBase64String(base64));
        } catch {
            return null;
        }
    }

    public static Bitmap? BytesToBitmap(byte[]? bytes) {
        if (bytes is not { Length: > 0 }) { return null; }

        try {
            using var memory = new System.IO.MemoryStream(bytes);
            using var tempBmp = new Bitmap(memory);

            // Kopie löst die Stream-Bindung; bei Argb exakt per Clone, sonst kanonisch per DrawImage
            return tempBmp.PixelFormat == PixelFormat.Format32bppArgb
                ? tempBmp.Clone(new Rectangle(0, 0, tempBmp.Width, tempBmp.Height), PixelFormat.Format32bppArgb)
                : new Bitmap(tempBmp);
        } catch {
            return null;
        }
    }

    public static byte[]? BitmapBytes(Bitmap? bmp, ImageFormat bFormat) {
        if (bmp is null) { return null; }
        // Argb ist kanonisch; bereits Argb wird ohne Kopie gespeichert, damit Encode → Decode → Encode byteidentisch bleibt
        if (bmp.PixelFormat != PixelFormat.Format32bppArgb) {
            bmp = Bitmap_ChangePixelFormat(bmp);
            if (bmp is null) { return null; }
        }

        try {
            using var memory = new System.IO.MemoryStream();
            bmp.Save(memory, bFormat);

            var bytes = memory.ToArray();
            return bFormat.Guid == ImageFormat.Png.Guid ? Png_Kanonisch(bytes) : bytes;
        } catch {
            return null;
        }
    }

    /// <summary>
    /// Bild als Base64-String. Nur mit PNG ist Encode → Decode → Encode byteidentisch.
    /// </summary>
    public static string BitmapToBase64(Bitmap? bmp, ImageFormat bFormat) => BitmapBytes(bmp, bFormat) is { } bytes ? Convert.ToBase64String(bytes) : string.Empty;

    public static Color ColorParse(string input) {
        if (string.IsNullOrEmpty(input)) { return Color.Transparent; }
        return ColorTryParse(input, out var color) ? color : Color.Transparent;
    }

    public static bool ColorTryParse(string input, out Color color) {
        color = Color.Transparent; // Standardwert bei Fehler

        if (string.IsNullOrWhiteSpace(input)) { return false; }

        input = input.Trim().ToLowerInvariant();

        if (input.StartsWith('#')) { input = input[1..]; }

        if (!(input.Length is 6 or 8 && input.ContainsOnlyChars(Char_Numerals + "abcdef"))) { return false; }

        try {
            switch (input.Length) {
                case 6: // RGB
                    {
                        var r = int.Parse(input.AsSpan(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                        var g = int.Parse(input.AsSpan(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                        var b = int.Parse(input.AsSpan(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                        color = Color.FromArgb(255, r, g, b);
                        return true;
                    }

                case 8: // ARGB
                    {
                        var a = int.Parse(input.AsSpan(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                        var r = int.Parse(input.AsSpan(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                        var g = int.Parse(input.AsSpan(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                        var b = int.Parse(input.AsSpan(6, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                        color = Color.FromArgb(a, r, g, b);
                        return true;
                    }
            }
        } catch {
            return false;
        }
        // 1. Versuche als Integer zu parsen (ARGB)
        if (int.TryParse(input, out var intValue)) {
            color = Color.FromArgb(intValue);
            return true;
        }
        return false;
    }

    /// <summary>
    /// Löst nie einen Fehler aus. Kann der Wert nicht geparsed werden, wird DateTime.UtcNow zurückgegeben.
    /// </summary>
    /// <param name="s"></param>
    /// <returns></returns>
    public static DateTime DateTimeParse(string s) {
        if (string.IsNullOrEmpty(s)) { return DateTime.UtcNow; }
        if (DateTimeTryParse(s, out var result)) { return result; }
        //Develop.DebugPrint(ErrorType.Warning, "Datum kann nicht geparsed werden: " + s);
        return DateTime.UtcNow;
    }

    public static bool DateTimeTryParse(string s, out DateTime result) {
        // https://docs.microsoft.com/de-de/dotnet/standard/base-types/standard-date-and-time-format-strings?view=netframework-4.8
        result = default;
        if (string.IsNullOrEmpty(s)) { return false; }

        s = s.TrimEnd(" Uhr");

        s = s.Trim();

        // Versuche, das Datum und die Uhrzeit mit den definierten Formaten zu parsen.
        if (DateTime.TryParseExact(s, DateTimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out result)) { return true; }

        // ISO-Roundtrip ("2026-09-26T21:03:33.3898329Z"), wie ihn die JSON-Serialisierung erzeugt.
        // Bewusst als EINZIGES Format probiert: Zusammen mit weiteren Formaten im selben
        // TryParseExact-Aufruf matcht "o" nicht mehr. RoundtripKind erhält die UTC-Ticks ohne Zonen-Konvertierung.
        return DateTime.TryParseExact(s, "o", CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out result);
    }

    /// <summary>
    /// Löst nie einen Fehler aus. Kann der Wert nicht geparsed werden, wird 0 zurückgegeben.
    /// </summary>
    /// <param name="s"></param>
    /// <returns></returns>
    public static double DoubleParse(string? s) => string.IsNullOrEmpty(s) ? 0 : DoubleTryParse(s, out var v) ? v : 0f;

    /// <summary>
    /// Versucht einen String in ein Double zu parsen, unabhängig von lokalen Trennzeichen.
    /// </summary>
    public static bool DoubleTryParse(string? s, out double result) {
        result = 0;
        var normalized = Normalize(s);
        if (normalized is null) { return false; }

        return double.TryParse(
            normalized,
            NumberStyles.Float | NumberStyles.AllowLeadingSign,
            CultureInfo.InvariantCulture,
            out result
        );
    }

    /// <summary>
    /// Löst nie einen Fehler aus. Kann der Wert nicht geparsed werden, wird 0 zurückgegeben.
    /// </summary>
    /// <param name="s"></param>
    /// <returns></returns>
    public static float FloatParse(string? s) => string.IsNullOrEmpty(s) ? 0 : FloatTryParse(s, out var v) ? v : 0f;

    /// <summary>
    /// Versucht einen String in ein Float zu parsen, nutzt die gleiche Logik wie DoubleTryParse.
    /// </summary>
    public static bool FloatTryParse(string? s, out float result) {
        result = 0;
        var normalized = Normalize(s);
        if (normalized is null) { return false; }

        return float.TryParse(
            normalized,
            NumberStyles.Float | NumberStyles.AllowLeadingSign,
            CultureInfo.InvariantCulture,
            out result
        );
    }

    /// <summary>
    /// Löst nie einen Fehler aus. Kann der Wert nicht geparsed werden, wird 0 zurückgegeben.
    /// </summary>
    /// <param name="s"></param>
    /// <returns></returns>
    public static int IntParse(string? s) => int.TryParse(s, out var v) ? v : 0;

    public static int IntParse(int? s) => s ?? 0;

    public static int IntParse(double? s) => s is null ? 0 : (int)Math.Round((double)s, 0, MidpointRounding.AwayFromZero);

    /// <summary>
    /// Löst nie einen Fehler aus. Kann der Wert nicht geparsed werden, wird 0 zurückgegeben.
    /// </summary>
    /// <param name="s"></param>
    /// <returns></returns>
    public static long LongParse(string? s) => long.TryParse(s, out var v) ? v : 0;

    public static float MmToPixel(float mM, int dPi) => mM * dPi / 25.4f;

    public static float PixelToMm(float pixel, int dPi) => pixel * 25.4f / dPi;

    public static string StringtoUtf8(this string s) => Encoding.Default.GetString(Encoding.UTF8.GetBytes(s));
  
    /// <summary>
    /// Wandelt das Bild in ein Format32bppArgb um.
    /// </summary>
    private static Bitmap? Bitmap_ChangePixelFormat(Image? oldBmp) {
        if (oldBmp is null) { return null; }
        CollectGarbage();
        return new Bitmap(oldBmp);
    }

    /// <summary>
    /// Entfernt alle PNG-Chunks außer IHDR, IDAT und IEND, da GDI+ Metadaten (pHYs, gAMA, sRGB) beim Decode verändert.
    /// </summary>
    private static byte[] Png_Kanonisch(byte[] png) {
        using var memory = new System.IO.MemoryStream();
        memory.Write(png, 0, 8); // PNG-Signatur
        var i = 8;
        var iend = false;
        while (i + 12 <= png.Length) {
            var len = (png[i] << 24) | (png[i + 1] << 16) | (png[i + 2] << 8) | png[i + 3];
            var total = 12 + len;
            if (i + total > png.Length) { break; }
            var type = Encoding.ASCII.GetString(png, i + 4, 4);
            if (type is "IHDR" or "IDAT" or "IEND") {
                memory.Write(png, i, total);
                if (type == "IEND") { iend = true; break; }
            }
            i += total;
        }
        // Ohne sauberes IEND die Originalbytes behalten
        return iend ? memory.ToArray() : png;
    }

    /// <summary>
    /// Die zentrale Logik: Bereinigt den String und bringt ihn in ein Format (Punkt als Dezimaltrenner),
    /// das von InvariantCulture verstanden wird.
    /// </summary>
    private static string? Normalize(string? s) {
        if (string.IsNullOrWhiteSpace(s)) { return null; }

        var input = s.Trim();

        // 1. Vorzeichen behandeln
        var isNegative = input.StartsWith('-');
        if (isNegative || input.StartsWith('+')) {
            input = input[1..];
        }

        if (input.Length == 0) { return null; }

        // 2. Exponent (z.B. e+10) isolieren, damit er nicht durch die Trenner-Logik läuft
        var exponent = "";
        var expIdx = input.IndexOfAny(new[] { 'e', 'E' });
        if (expIdx >= 0) {
            exponent = input[expIdx..];
            input = input[..expIdx];
        }

        // 3. Trenner-Analyse (Punkt vs. Komma)
        var lastDot = input.LastIndexOf('.');
        var lastComma = input.LastIndexOf(',');

        // Wir definieren den LETZTEN Trenner als das Dezimalzeichen
        var decimalIdx = Math.Max(lastDot, lastComma);

        var cleanNumber = new StringBuilder();
        if (isNegative)
            cleanNumber.Append('-');

        if (decimalIdx == -1) {
            // Keine Trenner vorhanden: Nur Ziffern erlaubt
            foreach (var c in input) {
                if (!char.IsDigit(c)) { return null; }
                cleanNumber.Append(c);
            }
        } else {
            // Trenner vorhanden: Vorkommateil säubern, Nachkommateil prüfen
            var integerPart = input[..decimalIdx];
            var fractionalPart = input[(decimalIdx + 1)..];

            // Tausender-Gruppierung: alle Gruppen nach der ersten müssen exakt 3 Ziffern haben.
            // Sonst ist der Text kein sauberer Zahlenwert (z. B. „15.06.2026“), sondern
            // vermutlich Datum/Text — null, damit die Aufrufer die Datums-Logik versuchen.
            var gruppen = integerPart.Split('.', ',');
            if (gruppen.Length > 1 && (gruppen[0].Length is 0 or > 3 || gruppen.Skip(1).Any(g => g.Length != 3))) { return null; }

            // Vorkommateil: Ziffern behalten, Punkte/Kommas ignorieren (Tausendertrenner)
            foreach (var c in integerPart) {
                if (char.IsDigit(c))
                    cleanNumber.Append(c);
                else if (c is '.' or ',') { continue; } else { return null; }
            }

            // Dezimalpunkt für InvariantCulture setzen
            cleanNumber.Append('.');

            // Nachkommateil: NUR Ziffern erlaubt
            foreach (var c in fractionalPart) {
                if (!char.IsDigit(c)) { return null; }
                cleanNumber.Append(c);
            }
        }

        // Exponent wieder dran und fertig
        cleanNumber.Append(exponent);
        return cleanNumber.ToString();
    }

    #endregion
}