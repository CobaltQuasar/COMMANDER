namespace TimeCommander
{
    public static class RomanNumerals
    {
        private static readonly int[] Values =
        {
            1000, 900, 500, 400, 100, 90, 50, 40, 10, 9, 5, 4, 1
        };

        private static readonly string[] Symbols =
        {
            "M", "CM", "D", "CD", "C", "XC", "L", "XL", "X", "IX", "V", "IV", "I"
        };

        public static string ToRoman(int number)
        {
            if (number <= 0)
            {
                return "";
            }

            if (number >= 4000)
            {
                return number.ToString();
            }

            var result = new System.Text.StringBuilder();
            int remaining = number;
            for (int i = 0; i < Values.Length; i++)
            {
                while (remaining >= Values[i])
                {
                    result.Append(Symbols[i]);
                    remaining -= Values[i];
                }
            }

            return result.ToString();
        }
    }
}
