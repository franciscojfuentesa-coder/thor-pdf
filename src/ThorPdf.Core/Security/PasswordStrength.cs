namespace ThorPdf.Core.Security;

public enum PasswordLevel
{
    Empty,
    Weak,
    Acceptable,
    Strong,
}

/// <summary>Resultado de evaluar una contraseña: nivel y motivo en palabras para el usuario.</summary>
public sealed record PasswordAssessment(PasswordLevel Level, string Message);

/// <summary>
/// Evalúa contraseñas sin guardarlas ni enviarlas a ningún lado. Las reglas son deliberadamente simples y
/// conservadoras: largo, variedad de caracteres, repeticiones, secuencias y una lista corta de contraseñas comunes.
/// La recomendación es una frase de varias palabras o 16 caracteres o más.
/// </summary>
public static class PasswordStrength
{
    public const int RecommendedLength = 16;

    // Contraseñas y palabras muy usadas (en minúsculas). Una contraseña que las contiene casi completa es débil.
    private static readonly string[] Common =
    [
        "123456", "1234567", "12345678", "123456789", "1234567890", "password", "passw0rd", "contraseña", "contrasena", "clave",
        "qwerty", "qwertz", "asdfgh", "zxcvbn", "abc123", "admin", "administrador", "letmein", "welcome", "bienvenido",
        "iloveyou", "teamo", "monkey", "dragon", "master", "secret", "secreto", "chile", "santiago", "futbol", "colocolo",
        "000000", "111111", "121212", "654321", "987654321", "superman", "princesa", "familia", "usuario", "user", "test", "prueba",
    ];

    public static PasswordAssessment Evaluate(string password)
    {
        if (string.IsNullOrEmpty(password)) return new(PasswordLevel.Empty, "");
        int length = password.Length;
        string lower = password.ToLowerInvariant();

        bool hasLower = password.Any(char.IsLower), hasUpper = password.Any(char.IsUpper), hasDigit = password.Any(char.IsDigit);
        bool hasSymbol = password.Any(c => !char.IsLetterOrDigit(c));
        int classes = (hasLower ? 1 : 0) + (hasUpper ? 1 : 0) + (hasDigit ? 1 : 0) + (hasSymbol ? 1 : 0);
        int distinct = password.Distinct().Count();

        if (length < 8)
        {
            return new(PasswordLevel.Weak, L.F($"Débil: tiene {length} caracteres. Use al menos {RecommendedLength}, por ejemplo una frase de 4 o 5 palabras."));
        }
        // Palabra común con números o símbolos al principio o al final («contraseña2024», «!admin1»).
        string core = lower.Trim("0123456789!@#$%&*._-+=?¡¿ ".ToCharArray());
        if (Common.Any(c => (lower.Contains(c, StringComparison.Ordinal) && c.Length >= length - 3) ||
                            (core.Length > 0 && core.Contains(c, StringComparison.Ordinal) && core.Length - c.Length <= 2)))
        {
            return new(PasswordLevel.Weak, L.T("Débil: es una contraseña muy común o casi igual a una. Elija otra."));
        }
        if (distinct <= 3 || IsSequence(lower))
        {
            return new(PasswordLevel.Weak, L.T("Débil: repite caracteres o sigue una secuencia (como 1234 o abcd)."));
        }
        if (length < 12 || (classes == 1 && length < RecommendedLength))
        {
            return new(PasswordLevel.Weak, L.F($"Débil: es corta o poco variada. Use {RecommendedLength} caracteres o más, o una frase de varias palabras."));
        }
        if (length >= 20 || (length >= RecommendedLength && classes >= 2) || (length >= 14 && classes >= 3))
        {
            return new(PasswordLevel.Strong, L.T("Fuerte."));
        }
        return new(PasswordLevel.Acceptable, L.F($"Aceptable. Para mayor seguridad use {RecommendedLength} caracteres o más."));
    }

    /// <summary>Casi toda la contraseña es una secuencia ascendente o descendente de letras o cifras.</summary>
    private static bool IsSequence(string s)
    {
        if (s.Length < 4) return false;
        int up = 0, down = 0;
        for (int i = 1; i < s.Length; i++)
        {
            if (s[i] == s[i - 1] + 1) up++;
            else if (s[i] == s[i - 1] - 1) down++;
        }
        return up >= s.Length - 2 || down >= s.Length - 2;
    }
}
