using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using Reports.Services.UI;

namespace Reports.Services.Email;

/// <summary>The five transfer-notice emails (Assets/*.html).</summary>
public enum FineEmailKind { Parking, TransportReduced, Transport500, PoliceTraffic, PoliceCourtNotice }

/// <summary>What a fine email is filled with.</summary>
public sealed record FineEmailData(
    string FullName,
    string Fine,
    string Car,
    DateTime When,
    string Reservation,
    string Address,
    string Municipality,
    string Reason,
    decimal Amount);

/// <summary>A filled email: the header and footer images are inside the HTML; <see cref="Images"/> lists any separate inline attachments.</summary>
public sealed record FineEmail(
    FineEmailKind Kind,
    string Subject,
    string Html,
    IReadOnlyList<(string ContentId, string FileName, byte[] Bytes)> Images)
{
    public string Title => FineEmailTemplates.Title(Kind);
}

public static class FineEmailTemplates
{
    public static string Title(FineEmailKind kind) => kind switch
    {
        FineEmailKind.Parking => "דוח חניה",
        FineEmailKind.TransportReduced => "נת״צ (יופחת ל-₪500)",
        FineEmailKind.Transport500 => "נת״צ ₪500",
        FineEmailKind.PoliceTraffic => "דוח תעבורה משטרה",
        FineEmailKind.PoliceCourtNotice => "הודעה לפני הזמנה לדין",
        _ => kind.ToString(),
    };

    private static string FileOf(FineEmailKind kind) => kind switch
    {
        FineEmailKind.Parking => "parking_fine",
        FineEmailKind.TransportReduced => "transport_reduced",
        FineEmailKind.Transport500 => "transport_500",
        FineEmailKind.PoliceTraffic => "police_traffic",
        FineEmailKind.PoliceCourtNotice => "police_court_notice",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    public static bool IsPolice(string? municipality) =>
        (municipality ?? "").Contains("משטר", StringComparison.Ordinal);

    public static bool IsPublicTransport(string? reason)
    {
        var r = (reason ?? "").Replace("\"", "״").Replace("'", "׳");
        return r.Contains("תחבורה ציבורית", StringComparison.Ordinal) || r.Contains("נת״צ", StringComparison.Ordinal);
    }

    /// <summary>
    /// Police (the authority is the police): no amount → court notice; a parking / handicap offence → parking;
    /// otherwise traffic. Public transport (by the reason): ₪2000+ → reduced, otherwise ₪500. Everything else: parking.
    /// </summary>
    public static FineEmailKind Choose(string? municipality, string? reason, decimal amount)
    {
        if (IsPolice(municipality))
        {
            if (amount <= 0) return FineEmailKind.PoliceCourtNotice;
            var r = reason ?? "";
            if (r.Contains("חני", StringComparison.Ordinal) || r.Contains("נכה", StringComparison.Ordinal) || r.Contains("נכים", StringComparison.Ordinal))
                return FineEmailKind.Parking;
            return FineEmailKind.PoliceTraffic;
        }
        if (IsPublicTransport(reason))
            return amount >= 2000 ? FineEmailKind.TransportReduced : FineEmailKind.Transport500;
        return FineEmailKind.Parking;
    }

    /// <param name="brand">"goto" / "autotel" (the CRM the case is in).</param>
    /// <param name="leasing">Leasing customers get the leasing footer.</param>
    public static FineEmail Build(FineEmailData d, string brand, bool leasing, FineEmailKind? kind = null)
    {
        var k = kind ?? Choose(d.Municipality, d.Reason, d.Amount);
        var html = LoadText($"Assets/{FileOf(k)}.html").TrimStart('﻿');

        var subjectMatch = Regex.Match(html, @"<!--subject:\s*(.*?)-->");
        var subject = subjectMatch.Success ? subjectMatch.Groups[1].Value.Trim() : "הודעה על הסבת דוח {Fine}";
        html = Regex.Replace(html, @"<!--subject:.*?-->\s*", "");

        var values = new Dictionary<string, string>
        {
            ["FullName"] = d.FullName.Trim(),
            ["Fine"] = d.Fine.Trim(),
            ["Car"] = d.Car.Trim(),
            ["Date"] = d.When.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
            ["Time"] = d.When.ToString("HH:mm", CultureInfo.InvariantCulture),
            ["Reservation"] = d.Reservation.Trim(),
            ["Address"] = d.Address.Trim(),
            ["Municipality"] = d.Municipality.Trim(),
            ["Reason"] = d.Reason.Trim(),
            ["Cost"] = Money(d.Amount),
            ["ReducedCost"] = Money(d.Amount / 4),
        };
        string Fill(string s) => Regex.Replace(s, @"\{(\w+)\}",
            m => values.TryGetValue(m.Groups[1].Value, out var v) ? Encode(v) : m.Value);

        // The images go in the body itself, as the CRM's own email editor keeps pasted images: the CRM turns
        // them into inline parts when it sends. (Separate attachments with "cid:" links arrived as plain
        // attachments, with nothing shown in the body.)
        var headerBrand = brand is "autotel" ? "autotel" : "goto";
        var footerBrand = leasing ? "leasing" : headerBrand;
        html = Fill(html)
            .Replace("src=\"header.png\"", $"src=\"{DataUri($"Assets/{headerBrand}_header.png")}\"")
            .Replace("src=\"footer.png\"", $"src=\"{DataUri($"Assets/{footerBrand}_footer.png")}\"");

        return new FineEmail(k, Regex.Replace(subject, @"\{(\w+)\}", m => values.GetValueOrDefault(m.Groups[1].Value, m.Value)), html, []);
    }

    /// <summary>A made-up fine for test emails (no real customer data).</summary>
    public static FineEmailData Sample(FineEmailKind kind) => new(
        FullName: "ישראל ישראלי (בדיקה)",
        Fine: "90000001",
        Car: "123-45-678",
        When: new DateTime(2026, 12, 1, 14, 35, 0),
        Reservation: "1234567",
        Address: "רחוב הדוגמה 10, תל אביב-יפו",
        Municipality: kind is FineEmailKind.PoliceTraffic or FineEmailKind.PoliceCourtNotice ? "משטרת ישראל" : "תל אביב-יפו",
        Reason: kind switch
        {
            FineEmailKind.PoliceTraffic => "נהיגה במהירות מופרזת",
            FineEmailKind.PoliceCourtNotice => "אי ציות לתמרור עצור",
            FineEmailKind.TransportReduced or FineEmailKind.Transport500 => "נסיעה בנתיב תחבורה ציבורית",
            _ => "חניה במקום אסור",
        },
        Amount: kind switch
        {
            FineEmailKind.TransportReduced => 2000,
            FineEmailKind.Transport500 => 500,
            FineEmailKind.PoliceTraffic => 1000,
            FineEmailKind.PoliceCourtNotice => 0,
            _ => 250,
        });

    private static string Money(decimal amount) =>
        "₪" + decimal.Round(amount, 2).ToString("#,0.##", CultureInfo.InvariantCulture);

    private static string DataUri(string path) => "data:image/png;base64," + Convert.ToBase64String(LoadBytes(path));

    private static string Encode(string s) => System.Net.WebUtility.HtmlEncode(s);

    private static string LoadText(string path)
    {
        using var reader = new StreamReader(Open(path), Encoding.UTF8);
        return reader.ReadToEnd();
    }

    private static byte[] LoadBytes(string path)
    {
        using var stream = Open(path);
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return ms.ToArray();
    }

    private static Stream Open(string path) =>
        Application.GetResourceStream(new Uri($"pack://application:,,,/{path}"))?.Stream
        ?? throw new UserFacingException($"התבנית {path} חסרה בהתקנה.");
}
