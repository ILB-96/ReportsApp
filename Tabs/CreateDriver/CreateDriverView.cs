using System.Text.Json;
using System.Windows;
using Reports.Services.Drivers;
using Reports.ViewModels;

namespace Reports.Tabs.CreateDriver;

/// <summary>Create Driver: link → details → rental → documents (reviewed with a preview before sending).</summary>
public sealed class CreateDriverView : DriverFormViewModel
{
    private string _transferText = string.Empty;
    private PreparedDriverDocuments? _documents;
    private string _documentsFingerprint = string.Empty;
    private PreparedDocument? _selectedDocument;

    public CreateDriverView() : base(stepCount: 4)
    {
        RequireDriverSubmissionFields();
        RequireReservationFields();
    }

    /// <summary>Which fine is being transferred (a queue from the Transfer page), and its place in the queue.</summary>
    public string TransferText
    {
        get => _transferText;
        set
        {
            if (!SetField(ref _transferText, value ?? string.Empty)) return;
            OnPropertyChanged(nameof(TransferVisibility));
        }
    }

    public Visibility TransferVisibility => TransferText.Length == 0 ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>The documents built for the details as they were then (null = not prepared yet).</summary>
    public PreparedDriverDocuments? Documents
    {
        get => _documents;
        private set
        {
            _documents = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(DocumentItems));
            OnPropertyChanged(nameof(DocumentsSummary));
        }
    }

    public IReadOnlyList<PreparedDocument> DocumentItems => _documents?.Items ?? [];

    public PreparedDocument? SelectedDocument
    {
        get => _selectedDocument;
        set => SetField(ref _selectedDocument, value);
    }

    public string DocumentsSummary => _documents is null
        ? "המסמכים עוד לא הוכנו."
        : _documents.MissingCount == 0
            ? $"כל {_documents.Items.Count} המסמכים מוכנים."
            : $"{_documents.Items.Count - _documents.MissingCount} מוכנים, {_documents.MissingCount} חסרים (באדום). אפשר לשלוח גם כך.";

    public void SetDocuments(PreparedDriverDocuments documents, string fingerprint)
    {
        _documentsFingerprint = fingerprint;
        Documents = documents;
    }

    /// <summary>True when the documents were built from exactly these details.</summary>
    public bool DocumentsMatch(string fingerprint) => _documents is not null && _documentsFingerprint == fingerprint;

    /// <summary>The details the documents depend on, as one string (any change means preparing again).</summary>
    public static string Fingerprint(DriverSubmission submission, Reports.Services.Reservation.ReservationReceipt reservation) =>
        JsonSerializer.Serialize(new object[] { submission, reservation });

    public override void ClearFields(bool keepUrl = false)
    {
        base.ClearFields(keepUrl);
        _documentsFingerprint = string.Empty;
        SelectedDocument = null;
        Documents = null;
    }
}
