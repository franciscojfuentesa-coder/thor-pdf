#if THOR_PRUEBAS
using Android.Content;
using Android.Database;
using Android.OS;
using Android.Provider;
using ThorPdf.Core.Pdf;
using Uri = Android.Net.Uri;

namespace ThorPdf.Movil;

/// <summary>Hace de «otra aplicación» que entrega documentos. Solo en el APK de las pruebas: el que se entrega no tiene ningún proveedor.</summary>
[ContentProvider(["cl.thorpdf.experimental.pruebas"], Name = "thorpdf.pruebas.Documentos", Exported = false, GrantUriPermissions = true)]
public sealed class PruebasDocumentos : ContentProvider
{
    internal static Uri Address(string name) => Uri.Parse("content://cl.thorpdf.experimental.pruebas/" + Uri.Encode(name))!;

    public override bool OnCreate() => true;

    public override string GetType(Uri uri) => "application/pdf";

    public override ICursor Query(Uri uri, string[]? projection, string? selection, string[]? selectionArgs, string? sortOrder)
    {
        var row = new MatrixCursor([IOpenableColumns.DisplayName, IOpenableColumns.Size]);
        row.NewRow()!.Add(uri.LastPathSegment)!.Add(null);
        return row;
    }

    public override ParcelFileDescriptor OpenFile(Uri uri, string mode)
    {
        string path = System.IO.Path.Combine(Context!.CacheDir!.AbsolutePath, Guid.NewGuid().ToString("N"));
        File.WriteAllBytes(path, uri.LastPathSegment == "Muestra.pdf" ? Pruebas.Sample() : TestDocument.Build(40));
        var file = ParcelFileDescriptor.Open(new Java.IO.File(path), ParcelFileMode.ReadOnly)!;
        File.Delete(path);
        return file;
    }

    public override int Delete(Uri uri, string? selection, string[]? selectionArgs) => 0;
    public override Uri? Insert(Uri uri, ContentValues? values) => null;
    public override int Update(Uri uri, ContentValues? values, string? selection, string[]? selectionArgs) => 0;
}
#endif
