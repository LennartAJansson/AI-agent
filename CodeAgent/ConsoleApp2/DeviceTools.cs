using System.ComponentModel;
using System.Globalization;
using Windows.Devices.Geolocation;

internal sealed class DeviceTools
{
    [Description("Get the name of the computer running this application.")]
    public string GetComputerName() => Environment.MachineName;

    [Description("Get the current local date, time and time zone of the computer running this application.")]
    public string GetCurrentTime() => $"{DateTimeOffset.Now:O} ({TimeZoneInfo.Local.Id})";

    [Description("Get the computer's current geographic position using Windows location services. This may request the user's permission.")]
    public async Task<string> GetPositionAsync(CancellationToken cancellationToken)
    {
        var completion = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            using var form = new Form
            {
                Text = "Hämtar position",
                Width = 400,
                Height = 140,
                StartPosition = FormStartPosition.CenterScreen
            };
            using var closed = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            form.Controls.Add(new Label
            {
                Text = "Windows platstjänster används för att hämta din position.",
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleCenter
            });
            form.FormClosed += (_, _) =>
            {
                closed.Cancel();
                if (cancellationToken.IsCancellationRequested)
                    completion.TrySetCanceled(cancellationToken);
                else
                    completion.TrySetResult("Position unavailable: the location request was canceled.");
            };
            form.Shown += async (_, _) =>
            {
                try
                {
                    var access = await Geolocator.RequestAccessAsync().AsTask(closed.Token);
                    if (access != GeolocationAccessStatus.Allowed)
                    {
                        completion.TrySetResult($"Position unavailable: Windows location access is {access}. Check Windows location privacy settings.");
                        return;
                    }

                    var locator = new Geolocator();
                    var location = await locator.GetGeopositionAsync(TimeSpan.FromMinutes(1), TimeSpan.FromSeconds(20)).AsTask(closed.Token);
                    var position = location.Coordinate.Point.Position;
                    completion.TrySetResult(string.Create(CultureInfo.InvariantCulture,
                        $"Latitude: {position.Latitude}, longitude: {position.Longitude}, accuracy: {location.Coordinate.Accuracy} meters."));
                }
                catch (OperationCanceledException) when (closed.IsCancellationRequested)
                {
                    if (cancellationToken.IsCancellationRequested)
                        completion.TrySetCanceled(cancellationToken);
                    else
                        completion.TrySetResult("Position unavailable: the location request was canceled.");
                }
                catch (Exception ex)
                {
                    completion.TrySetException(ex);
                }
                finally
                {
                    if (!form.IsDisposed)
                        form.Close();
                }
            };
            Application.Run(form);
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return await completion.Task;
    }
}
