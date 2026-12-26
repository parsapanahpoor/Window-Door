namespace Window.Domain.Validation
{
    /// <summary>National codes are identifiers, not numbers. Preserve leading zeros.</summary>
    public static class NationalCodeText
    {
        public const string InvalidMessage = "کد ملی باید دقیقاً ۱۰ رقم باشد.";
        // Explicit Unicode ranges keep browser and server validation consistent.
        public const string InputPattern = @"^(?![0۰٠]{10}$)[0-9۰-۹٠-٩]{10}$";

        public static string Normalize(string? value)
        {
            if (value is null) return string.Empty;
            var result = value.ToCharArray();
            for (var i = 0; i < result.Length; i++)
            {
                var digit = result[i];
                if (digit >= '۰' && digit <= '۹')
                    result[i] = (char)('0' + digit - '۰');
                else if (digit >= '٠' && digit <= '٩')
                    result[i] = (char)('0' + digit - '٠');
            }
            return new string(result);
        }

        public static bool IsValid(string? value)
        {
            var normalized = Normalize(value);
            if (normalized.Length != 10) return false;
            var nonZero = false;
            foreach (var digit in normalized)
            {
                if (digit < '0' || digit > '9') return false;
                nonZero |= digit != '0';
            }
            return nonZero;
        }
    }
}
