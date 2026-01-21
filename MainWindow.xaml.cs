using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Diagnostics; // Required for Stopwatch
using System.IO;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.Storage.Pickers;
using WinRT.Interop; // Required for InitializeWithWindow.Initialize
using System.Collections.Generic;
using System.Linq; // For LINQ operations like .Any() and .Contains()
using System.Text; // For Encoding

// Define your data model class for displaying in the DataGrid
public class ImageMetadata
{
    public string? FileName { get; set; } // Will hold the base filename (e.g., DSC00002.JPG)
    public string? ImageID { get; set; }  // Will hold the value of Sony_0x2043
    public bool ImageIDWritten { get; set; } = false; // To indicate if write operation was successful
}

namespace ExifToolApp
{
    public sealed partial class MainWindow : Window
    {
        // This variable is no longer used for storing the raw ExifTool CSV output,
        // as the CSV export now reconstructs from _parsedMetadata.
        private string _extractedCsvContent = string.Empty;
        // Stores the parsed data (FileName and ImageID) for displaying in the DataGrid
        private List<ImageMetadata> _parsedMetadata = new List<ImageMetadata>();

        public MainWindow()
        {
            this.InitializeComponent();
            this.Title = "ExifTool ImageID Extractor";
        }

        /// <summary>
        /// Escapes double quotes within a string to be safely embedded within
        /// another set of double quotes in a command-line argument.
        /// Also removes potentially problematic control characters.
        /// </summary>
        /// <param name="input">The string to sanitize.</param>
        /// <returns>The sanitized string.</returns>
        private string SanitizeForCommandLine(string input)
        {
            if (string.IsNullOrEmpty(input))
                return string.Empty;

            // Remove any control characters (like newlines, carriage returns, nulls) that could break arguments
            // Keep tabs if they are truly intended and don't break.
            StringBuilder sb = new StringBuilder();
            foreach (char c in input)
            {
                if (char.IsControl(c) && c != '\t') // Allow tab, but remove others
                {
                    Debug.WriteLine($"DEBUG: SanitizeForCommandLine: Removed control character U+{(int)c:X04} from ImageID.");
                    continue; // Skip control characters
                }
                sb.Append(c);
            }
            string cleanedInput = sb.ToString();

            // Escape any existing double quotes within the string by doubling them
            // This is a common method for arguments within double quotes
            return cleanedInput.Replace("\"", "\"\"");
        }


        private async void ExtractImageIDs_Click(object sender, RoutedEventArgs e)
        {
            // --- UI Reset and Status Update ---
            OutputTextBox.Visibility = Visibility.Visible; // Show status messages
            MetadataDataGrid.Visibility = Visibility.Collapsed; // Hide the DataGrid during processing
            MetadataDataGrid.ItemsSource = null; // Clear previous items in DataGrid
            ExportCsvButton.IsEnabled = false; // Disable export button until data is ready
            WriteImageIDsButton.IsEnabled = false; // Disable write button until data is ready
            _parsedMetadata.Clear(); // Clear previous parsed data
            OutputTextBox.Text = "Processing images...\n"; // Initial status message

            // --- Initialize Progress and Timer visibility ---
            MainProgressBar.Visibility = Visibility.Visible;
            ProgressStatusText.Visibility = Visibility.Visible;
            TimerContainer.Visibility = Visibility.Visible; // Show the container
            TimerText.Text = "Elapsed: 00:00.000"; // Initialize timer text
            EstimatedTimeRemainingText.Text = "Est. remaining: --:--"; // Initialize estimate text
            MainProgressBar.IsIndeterminate = false; // Start with determinate for file copying
            MainProgressBar.Value = 0;

            // --- File Picker Setup ---
            var picker = new FileOpenPicker();
            picker.ViewMode = PickerViewMode.Thumbnail;
            picker.FileTypeFilter.Add(".jpg");
            picker.FileTypeFilter.Add(".jpeg");
            picker.FileTypeFilter.Add(".png");
            picker.FileTypeFilter.Add(".arw"); // Sony RAW files

            // Get the current window's handle for the picker (essential for WinUI 3)
            IntPtr hwnd = WindowNative.GetWindowHandle(this);
            InitializeWithWindow.Initialize(picker, hwnd);

            // Let the user select multiple files
            IReadOnlyList<StorageFile> selectedFiles = await picker.PickMultipleFilesAsync();

            if (selectedFiles == null || selectedFiles.Count == 0)
            {
                OutputTextBox.Text = "No files selected for processing.";
                ResetProgressAndTimer(null); // No stopwatch started yet
                return; // Exit if no files were picked
            }

            // --- Start Stopwatch AFTER file selection ---
            Stopwatch stopwatch = Stopwatch.StartNew();

            // --- Prepare Jpeg Folder for Copying ---
            string jpegFolderPath = Path.Combine(AppContext.BaseDirectory, "Jpeg");
            Debug.WriteLine($"DEBUG: Jpeg folder path: {jpegFolderPath}");

            if (!Directory.Exists(jpegFolderPath))
            {
                try
                {
                    Directory.CreateDirectory(jpegFolderPath);
                    Debug.WriteLine("DEBUG: Jpeg folder created.");
                }
                catch (Exception ex)
                {
                    OutputTextBox.Text = $"Error creating 'Jpeg' folder at {jpegFolderPath}: {ex.Message}";
                    Debug.WriteLine($"DEBUG: Error creating Jpeg folder: {ex.Message}");
                    ResetProgressAndTimer(stopwatch); // Reset UI
                    return;
                }
            }

            // --- Clear Existing Files in Jpeg Folder ---
            OutputTextBox.Text += "Clearing previous files in Jpeg folder...\n";
            try
            {
                string[] filesInJpegFolder = Directory.GetFiles(jpegFolderPath);
                Debug.WriteLine($"DEBUG: Found {filesInJpegFolder.Length} files in Jpeg folder before clearing.");
                foreach (string file in filesInJpegFolder)
                {
                    File.Delete(file);
                    Debug.WriteLine($"DEBUG: Deleted: {file}");
                }
            }
            catch (Exception ex)
            {
                OutputTextBox.Text += $"Warning: Could not clear all files in 'Jpeg' folder: {ex.Message}\n";
                Debug.WriteLine($"DEBUG: Warning clearing Jpeg folder: {ex.Message}");
            }

            // --- Copy Selected Files to Jpeg Folder ---
            OutputTextBox.Text += "Copying selected files to Jpeg folder...\n";
            MainProgressBar.Maximum = selectedFiles.Count;
            MainProgressBar.Value = 0;
            int copiedCount = 0;

            foreach (var file in selectedFiles)
            {
                copiedCount++; // Increment count before processing this file

                // Update progress bar and text for file copying
                ProgressStatusText.Text = $"Copying file {copiedCount} of {selectedFiles.Count}: {file.Name}";
                TimerText.Text = $"Elapsed: {stopwatch.Elapsed.ToString(@"mm\:ss\.fff")}";

                // Calculate and update estimated time remaining
                if (stopwatch.Elapsed.TotalSeconds > 1 && copiedCount > 0) // Only estimate after a second and at least one file
                {
                    double avgTimePerFile = stopwatch.Elapsed.TotalMilliseconds / copiedCount;
                    double remainingFiles = selectedFiles.Count - copiedCount;
                    TimeSpan estimatedTimeRemaining = TimeSpan.FromMilliseconds(avgTimePerFile * remainingFiles);
                    EstimatedTimeRemainingText.Text = $"Est. remaining: {estimatedTimeRemaining.ToString(@"mm\:ss")}";
                }
                else
                {
                    EstimatedTimeRemainingText.Text = "Est. remaining: --:--";
                }

                MainProgressBar.Value = copiedCount; // Update progress for this file

                try
                {
                    if (!file.Name.StartsWith("DSC", StringComparison.OrdinalIgnoreCase) &&
                        !file.Name.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) &&
                        !file.Name.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase) &&
                        !file.Name.EndsWith(".arw", StringComparison.OrdinalIgnoreCase))
                    {
                        OutputTextBox.Text += $"Skipping non-DSC JPG/JPEG/ARW file: {file.Name}\n";
                        Debug.WriteLine($"DEBUG: Skipping file (not DSC or JPG/JPEG/ARW): {file.Name}");
                        continue; // Do not copy if skipped
                    }

                    StorageFolder destinationFolder = await StorageFolder.GetFolderFromPathAsync(jpegFolderPath);

                    await file.CopyAsync(destinationFolder, file.Name, NameCollisionOption.ReplaceExisting);
                    Debug.WriteLine($"DEBUG: Copied {file.Name} to {jpegFolderPath}");
                }
                catch (Exception ex)
                {
                    OutputTextBox.Text += $"Error copying {file.Name}: {ex.Message}\n";
                    Debug.WriteLine($"DEBUG: Error copying {file.Name}: {ex.Message}");
                }
            }

            if (copiedCount == 0) // Check copiedCount, not selectedFiles.Count, as files might have been skipped
            {
                OutputTextBox.Text = "No suitable DSC JPG/JPEG/ARW files were copied to the Jpeg folder for processing. Please select DSC JPG/JPEG/ARW files.";
                Debug.WriteLine("DEBUG: No files copied, exiting ExtractImageIDs_Click.");
                ResetProgressAndTimer(stopwatch); // Reset UI
                return;
            }

            OutputTextBox.Text += $"{copiedCount} files copied to '{jpegFolderPath}'.\n";

            // --- ExifTool Execution Setup (Read Operation) ---
            string exiftoolPath = Path.Combine(AppContext.BaseDirectory, "exiftool.exe");
            Debug.WriteLine($"DEBUG: ExifTool path: {exiftoolPath}");

            if (!File.Exists(exiftoolPath))
            {
                OutputTextBox.Text = $"Error: 'exiftool.exe' not found at {exiftoolPath}. Make sure it's copied to the application's output directory.";
                Debug.WriteLine($"DEBUG: exiftool.exe NOT found at {exiftoolPath}");
                ResetProgressAndTimer(stopwatch); // Reset UI
                return;
            }

            OutputTextBox.Text += "Running ExifTool to extract ImageIDs...\n";
            ProgressStatusText.Text = "Extracting metadata using ExifTool... (This may take a moment)"; // Indicate indeterminate process
            EstimatedTimeRemainingText.Text = "Estimating..."; // Clear previous estimate
            MainProgressBar.IsIndeterminate = true; // Switch to indeterminate progress for ExifTool run

            string readArguments = $"-csv -u -Sony_0x2043 -r -n -L \"{jpegFolderPath}\"";
            Debug.WriteLine($"DEBUG: ExifTool read arguments: {readArguments}");

            ProcessStartInfo startInfoRead = new ProcessStartInfo
            {
                FileName = exiftoolPath,
                Arguments = readArguments,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };

            using (Process processRead = new Process { StartInfo = startInfoRead })
            {
                try
                {
                    Debug.WriteLine("DEBUG: Starting ExifTool (read process).");
                    processRead.Start();

                    string standardOutput = await processRead.StandardOutput.ReadToEndAsync();
                    string errorOutput = await processRead.StandardError.ReadToEndAsync();

                    await Task.Run(() => processRead.WaitForExit());
                    Debug.WriteLine($"DEBUG: ExifTool (read) process exited with code: {processRead.ExitCode}");

                    Debug.WriteLine($"DEBUG: ExifTool (read) Standard Output (Raw Hex):\n{BitConverter.ToString(Encoding.UTF8.GetBytes(standardOutput))}");

                    Debug.WriteLine($"DEBUG: ExifTool (read) Standard Output:\n{standardOutput}");
                    Debug.WriteLine($"DEBUG: ExifTool (read) Error Output:\n{errorOutput}");

                    if (processRead.ExitCode == 0)
                    {
                        int errorOutputStartIndex = standardOutput.IndexOf(errorOutput.TrimStart('\r', '\n'));
                        if (errorOutputStartIndex > 0)
                        {
                            Debug.WriteLine($"DEBUG: Detected error output embedded in standard output. Truncating standard output at index {errorOutputStartIndex}");
                            standardOutput = standardOutput.Substring(0, errorOutputStartIndex);
                        }

                        if (string.IsNullOrWhiteSpace(standardOutput) || standardOutput.Trim().Equals("no matching files found", StringComparison.OrdinalIgnoreCase))
                        {
                            OutputTextBox.Text = "ExifTool ran successfully, but found no matching files with Sony_0x2043 tag. Ensure your images contain this tag and ExifTool arguments are correct.";
                            Debug.WriteLine("DEBUG: ExifTool (read) found no matching files or no relevant tag.");
                            OutputTextBox.Visibility = Visibility.Visible;
                            MetadataDataGrid.Visibility = Visibility.Collapsed;
                        }
                        else
                        {
                            _parsedMetadata = ParseCsvContent(standardOutput);

                            if (_parsedMetadata.Any())
                            {
                                Debug.WriteLine($"DEBUG: Successfully parsed {_parsedMetadata.Count} metadata entries.");
                                MetadataDataGrid.ItemsSource = _parsedMetadata;
                                OutputTextBox.Visibility = Visibility.Collapsed;
                                MetadataDataGrid.Visibility = Visibility.Visible;
                                ExportCsvButton.IsEnabled = true;
                                WriteImageIDsButton.IsEnabled = true;
                            }
                            else
                            {
                                OutputTextBox.Text = "ExifTool extracted data, but no ImageID/FileName pairs could be parsed. Check CSV format or if data was actually extracted.";
                                Debug.WriteLine("DEBUG: Parsed CSV, but no ImageID/FileName pairs found in _parsedMetadata.");
                                OutputTextBox.Visibility = Visibility.Visible;
                                MetadataDataGrid.Visibility = Visibility.Collapsed;
                            }
                        }
                    }
                    else
                    {
                        OutputTextBox.Text = $"ExifTool (read) process exited with error code: {processRead.ExitCode}\n" +
                                             $"Standard Output:\n{standardOutput}\n" +
                                             $"Error Output:\n{errorOutput}";
                        Debug.WriteLine("DEBUG: ExifTool (read) process exited with non-zero code.");
                        OutputTextBox.Visibility = Visibility.Visible;
                        MetadataDataGrid.Visibility = Visibility.Collapsed;
                    }
                }
                catch (Exception ex)
                {
                    OutputTextBox.Text = $"An error occurred trying to run ExifTool for reading: {ex.Message}";
                    Debug.WriteLine($"DEBUG: Exception running ExifTool (read): {ex.Message}");
                    OutputTextBox.Visibility = Visibility.Visible;
                    MetadataDataGrid.Visibility = Visibility.Collapsed;
                }
            }
            OutputTextBox.Text += $"\nImage ID extraction completed in {stopwatch.Elapsed.ToString(@"mm\:ss\.fff")}.\n";
            ResetProgressAndTimer(stopwatch); // Reset UI after completion
        }

        /// <summary>
        /// Parses the CSV content received from ExifTool to extract image metadata.
        /// It now relies on the 'SourceFile' column and derives 'FileName' from it.
        /// Includes more robust trimming and truncation to handle malformed lines from ExifTool output.
        /// </summary>
        /// <param name="csvContent">The raw CSV string from ExifTool.</param>
        /// <returns>A list of ImageMetadata objects.</returns>
        private List<ImageMetadata> ParseCsvContent(string csvContent)
        {
            var results = new List<ImageMetadata>();
            if (string.IsNullOrWhiteSpace(csvContent))
            {
                Debug.WriteLine("DEBUG: ParseCsvContent: CSV content is empty or whitespace.");
                return results;
            }

            string[] lines = csvContent.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                                       .Select(line => line.Trim())
                                       .ToArray();

            Debug.WriteLine($"DEBUG: ParseCsvContent: CSV has {lines.Length} lines after trimming and splitting.");

            if (lines.Length < 2)
            {
                Debug.WriteLine("DEBUG: ParseCsvContent: Less than 2 lines (header + data) in CSV after processing.");
                return results;
            }

            string[] headers = lines[0].Split(',');
            int sourceFileColIndex = -1;
            int imageIdColIndex = -1;

            for (int i = 0; i < headers.Length; i++)
            {
                if (headers[i].Trim().Equals("SourceFile", StringComparison.OrdinalIgnoreCase))
                {
                    sourceFileColIndex = i;
                    Debug.WriteLine($"DEBUG: ParseCsvContent: 'SourceFile' found at index {i}");
                }
                else if (headers[i].Trim().Equals("Sony_0x2043", StringComparison.OrdinalIgnoreCase))
                {
                    imageIdColIndex = i;
                    Debug.WriteLine($"DEBUG: ParseCsvContent: 'Sony_0x2043' found at index {i}");
                }
            }

            if (sourceFileColIndex == -1 || imageIdColIndex == -1)
            {
                Debug.WriteLine("DEBUG: ParseCsvContent: Required CSV columns 'SourceFile' or 'Sony_0x2043' not found in ExifTool output header.");
                return results;
            }

            for (int i = 1; i < lines.Length; i++)
            {
                string line = lines[i];
                line = line.Trim();

                string[] values = line.Split(',');

                if (values.Length > Math.Max(sourceFileColIndex, imageIdColIndex))
                {
                    string fullSourcePath = values[sourceFileColIndex].Trim();
                    string imageId = values[imageIdColIndex].Trim();

                    // Aggressively remove ANY leading or trailing double quotes first.
                    imageId = imageId.TrimStart('"').TrimEnd('"').Trim();

                    // Then, truncate any embedded "DEBUG:" strings (now that quotes are handled)
                    int debugStringIndex = imageId.IndexOf("DEBUG:", StringComparison.OrdinalIgnoreCase);
                    if (debugStringIndex != -1)
                    {
                        string originalMangledImageId = imageId;
                        imageId = imageId.Substring(0, debugStringIndex).Trim();
                        Debug.WriteLine($"DEBUG: ParseCsvContent: Truncated original mangled ImageID '{originalMangledImageId}' to clean '{imageId}'.");
                    }

                    string fileName = Path.GetFileName(fullSourcePath);

                    // TRUNCATE FILENAME IF IT CONTAINS "DEBUG:" 
                    int fileNameDebugIndex = fileName.IndexOf("DEBUG:", StringComparison.OrdinalIgnoreCase);
                    if (fileNameDebugIndex != -1)
                    {
                        string originalMangledFileName = fileName;
                        fileName = fileName.Substring(0, fileNameDebugIndex).Trim();
                        Debug.WriteLine($"DEBUG: ParseCsvContent: Truncated original mangled FileName '{originalMangledFileName}' to clean '{fileName}'.");
                    }


                    if (!string.IsNullOrWhiteSpace(imageId))
                    {
                        results.Add(new ImageMetadata
                        {
                            FileName = fileName,
                            ImageID = imageId
                        });
                        Debug.WriteLine($"DEBUG: Parsed Item {i}: FileName='{fileName}', ImageID='{imageId}' (from SourceFile: '{fullSourcePath}')");
                    }
                    else
                    {
                        Debug.WriteLine($"DEBUG: ParseCsvContent: Skipped line {i} due to empty ImageID after parsing/trimming: {line}");
                    }
                }
                else
                {
                    Debug.WriteLine($"DEBUG: ParseCsvContent: Line {i} has too few columns after split: {line}");
                }
            }
            return results;
        }

        // --- New method to write ImageIDs to files (saving a copy) ---
        private async void WriteImageIDs_Click(object sender, RoutedEventArgs e)
        {
            if (!_parsedMetadata.Any())
            {
                OutputTextBox.Text = "No Image IDs extracted to write. Please run 'Extract ImageIDs' first.";
                Debug.WriteLine("DEBUG: WriteImageIDs_Click: No parsed metadata found.");
                OutputTextBox.Visibility = Visibility.Visible;
                MetadataDataGrid.Visibility = Visibility.Collapsed;
                return;
            }

            // --- Initialize Progress and Timer visibility ---
            MainProgressBar.Visibility = Visibility.Visible;
            ProgressStatusText.Visibility = Visibility.Visible;
            TimerContainer.Visibility = Visibility.Visible; // Show the container
            TimerText.Text = "Elapsed: 00:00.000"; // Initialize timer text
            EstimatedTimeRemainingText.Text = "Est. remaining: --:--"; // Initialize estimate text
            MainProgressBar.IsIndeterminate = false; // Definite progress for writing
            MainProgressBar.Value = 0;
            MainProgressBar.Maximum = _parsedMetadata.Count;

            // --- Prompt user for output folder ---
            var folderPicker = new FolderPicker();
            folderPicker.SuggestedStartLocation = PickerLocationId.PicturesLibrary;
            folderPicker.FileTypeFilter.Add("*");

            IntPtr hwnd = WindowNative.GetWindowHandle(this);
            InitializeWithWindow.Initialize(folderPicker, hwnd);

            StorageFolder outputFolder = await folderPicker.PickSingleFolderAsync();

            if (outputFolder == null)
            {
                OutputTextBox.Text = "Image ID writing cancelled. No output folder selected.";
                Debug.WriteLine("DEBUG: WriteImageIDs_Click: Output folder selection cancelled.");
                ResetProgressAndTimer(null); // No stopwatch started yet
                // Re-enable buttons if no folder selected
                ExportCsvButton.IsEnabled = true;
                WriteImageIDsButton.IsEnabled = true;
                return;
            }

            // --- Start Stopwatch AFTER folder selection ---
            Stopwatch stopwatch = Stopwatch.StartNew();

            OutputTextBox.Text = $"Writing Image IDs to copies in: {outputFolder.Path}\n";
            Debug.WriteLine($"DEBUG: Selected output folder: {outputFolder.Path}");
            OutputTextBox.Visibility = Visibility.Visible;
            MetadataDataGrid.Visibility = Visibility.Collapsed;
            ExportCsvButton.IsEnabled = false;
            WriteImageIDsButton.IsEnabled = false;

            string exiftoolPath = Path.Combine(AppContext.BaseDirectory, "exiftool.exe");
            string jpegFolderPath = Path.Combine(AppContext.BaseDirectory, "Jpeg");

            int writtenCount = 0;
            int processedCount = 0;

            foreach (var metadata in _parsedMetadata)
            {
                processedCount++;
                // Update progress bar and text for current file
                ProgressStatusText.Text = $"Writing file {processedCount} of {_parsedMetadata.Count}: {metadata.FileName}";
                TimerText.Text = $"Elapsed: {stopwatch.Elapsed.ToString(@"mm\:ss\.fff")}";

                // Calculate and update estimated time remaining
                if (stopwatch.Elapsed.TotalSeconds > 1 && processedCount > 0) // Only estimate after a second and at least one file
                {
                    double avgTimePerFile = stopwatch.Elapsed.TotalMilliseconds / processedCount;
                    double remainingFiles = _parsedMetadata.Count - processedCount;
                    TimeSpan estimatedTimeRemaining = TimeSpan.FromMilliseconds(avgTimePerFile * remainingFiles);
                    EstimatedTimeRemainingText.Text = $"Est. remaining: {estimatedTimeRemaining.ToString(@"mm\:ss")}";
                }
                else
                {
                    EstimatedTimeRemainingText.Text = "Est. remaining: --:--";
                }
                MainProgressBar.Value = processedCount;

                metadata.ImageIDWritten = false;

                if (string.IsNullOrWhiteSpace(metadata.FileName) || string.IsNullOrWhiteSpace(metadata.ImageID))
                {
                    OutputTextBox.Text += $"Skipping invalid metadata entry: FileName='{metadata.FileName}', ImageID='{metadata.ImageID}'\n";
                    Debug.WriteLine($"DEBUG: WriteImageIDs_Click: Skipping invalid metadata for FileName='{metadata.FileName}', ImageID='{metadata.ImageID}'");
                    continue;
                }

                string sourceImagePath = Path.Combine(jpegFolderPath, metadata.FileName);
                string destinationImagePath = Path.Combine(outputFolder.Path, metadata.FileName);

                Debug.WriteLine($"DEBUG: Source Image Path for {metadata.FileName}: {sourceImagePath}");
                Debug.WriteLine($"DEBUG: Destination Image Path for {metadata.FileName}: {destinationImagePath}");

                if (!File.Exists(sourceImagePath))
                {
                    OutputTextBox.Text += $"Error: Source image file not found for writing: {sourceImagePath}\n";
                    Debug.WriteLine($"DEBUG: ERROR: Source file DOES NOT EXIST: {sourceImagePath}");
                    continue;
                }
                else
                {
                    Debug.WriteLine($"DEBUG: Source file EXISTS: {sourceImagePath}");
                }

                if (File.Exists(destinationImagePath))
                {
                    try
                    {
                        File.Delete(destinationImagePath);
                        Debug.WriteLine($"DEBUG: Deleted existing destination file: {destinationImagePath}");
                    }
                    catch (Exception ex)
                    {
                        OutputTextBox.Text += $"Error: Could not overwrite existing file {destinationImagePath}: {ex.Message}\n";
                        Debug.WriteLine($"DEBUG: ERROR: Failed to delete existing destination file: {destinationImagePath} - {ex.Message}");
                        continue;
                    }
                }

                string sanitizedImageID = SanitizeForCommandLine(metadata.ImageID);
                Debug.WriteLine($"DEBUG: Original ImageID for {metadata.FileName}: '{metadata.ImageID}' (Raw Hex: {BitConverter.ToString(Encoding.UTF8.GetBytes(metadata.ImageID))})");
                Debug.WriteLine($"DEBUG: Sanitized ImageID for {metadata.FileName}: '{sanitizedImageID}' (Raw Hex: {BitConverter.ToString(Encoding.UTF8.GetBytes(sanitizedImageID))})");


                string writeArguments = $"-UserComment=\"{sanitizedImageID}\" -o \"{destinationImagePath}\" \"{sourceImagePath}\"";

                Debug.WriteLine($"DEBUG: ExifTool write arguments for {metadata.FileName}: {writeArguments}");
                Debug.WriteLine($"DEBUG: Preparing to start ExifTool (write process) for {metadata.FileName}.");


                ProcessStartInfo startInfoWrite = new ProcessStartInfo
                {
                    FileName = exiftoolPath,
                    Arguments = writeArguments,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8
                };

                using (Process processWrite = new Process { StartInfo = startInfoWrite })
                {
                    try
                    {
                        Debug.WriteLine($"DEBUG: Starting ExifTool process for {metadata.FileName}.");
                        processWrite.Start();

                        string standardOutput = await processWrite.StandardOutput.ReadToEndAsync();
                        string errorOutput = await processWrite.StandardError.ReadToEndAsync();

                        await Task.Run(() => processWrite.WaitForExit());
                        Debug.WriteLine($"DEBUG: ExifTool (write) process for {metadata.FileName} exited with code: {processWrite.ExitCode}");
                        Debug.WriteLine($"DEBUG: ExifTool (write) Standard Output for {metadata.FileName}:\n{standardOutput}");
                        Debug.WriteLine($"DEBUG: ExifTool (write) Error Output for {metadata.FileName}:\n{errorOutput}");

                        if (processWrite.ExitCode == 0)
                        {
                            metadata.ImageIDWritten = true;
                            writtenCount++;
                            OutputTextBox.Text += $"Successfully wrote ImageID '{metadata.ImageID}' to copy '{metadata.FileName}' in '{outputFolder.Name}'.\n";
                        }
                        else
                        {
                            OutputTextBox.Text += $"Error writing ImageID to copy '{metadata.FileName}': ExifTool exited with code {processWrite.ExitCode}\n";
                            OutputTextBox.Text += $"ExifTool (write) Error Output for {metadata.FileName}:\n{errorOutput}";
                        }
                    }
                    catch (Exception ex)
                    {
                        OutputTextBox.Text += $"Exception writing ImageID to copy '{metadata.FileName}': {ex.Message}\n";
                        Debug.WriteLine($"DEBUG: Exception running ExifTool (write) for {metadata.FileName}: {ex.Message}");
                    }
                }

                // Add a small delay to prevent resource contention, especially for many files
                await Task.Delay(50); // Delay 50 milliseconds
            }

            OutputTextBox.Text += $"\nFinished writing Image IDs to copies. {writtenCount} out of {_parsedMetadata.Count} files updated and saved to '{outputFolder.Path}'.\n";
            Debug.WriteLine("DEBUG: WriteImageIDs_Click: Finished processing all files.");

            ResetProgressAndTimer(stopwatch); // Reset UI after completion

            // Re-enable buttons
            ExportCsvButton.IsEnabled = true;
            WriteImageIDsButton.IsEnabled = true;
        }


        // --- Export CSV Logic (Exports the full raw CSV from DataGrid data) ---
        private async void ExportCsv_Click(object sender, RoutedEventArgs e)
        {
            if (!_parsedMetadata.Any())
            {
                OutputTextBox.Text = "No data to export.";
                Debug.WriteLine("DEBUG: ExportCsv_Click: No parsed metadata to export.");
                OutputTextBox.Visibility = Visibility.Visible;
                MetadataDataGrid.Visibility = Visibility.Collapsed;
                return;
            }

            // --- Initialize Progress and Timer visibility ---
            MainProgressBar.Visibility = Visibility.Visible;
            ProgressStatusText.Visibility = Visibility.Visible;
            TimerContainer.Visibility = Visibility.Visible; // Show the container
            TimerText.Text = "Elapsed: 00:00.000"; // Initialize timer text
            EstimatedTimeRemainingText.Text = "Est. remaining: --:--"; // Initialize estimate text
            MainProgressBar.IsIndeterminate = true; // Indeterminate progress for file export (quick operation)
            MainProgressBar.Value = 0;

            var savePicker = new FileSavePicker();
            savePicker.SuggestedStartLocation = PickerLocationId.DocumentsLibrary;
            savePicker.FileTypeChoices.Add("CSV File", new List<string>() { ".csv" });
            savePicker.SuggestedFileName = "ImageIDs_Extracted";

            IntPtr hwnd = WindowNative.GetWindowHandle(this);
            InitializeWithWindow.Initialize(savePicker, hwnd);

            StorageFile file = await savePicker.PickSaveFileAsync();
            if (file != null)
            {
                // --- Start Stopwatch AFTER file selection ---
                Stopwatch stopwatch = Stopwatch.StartNew();

                ProgressStatusText.Text = "Exporting CSV...";
                try
                {
                    StringBuilder csvBuilder = new StringBuilder();
                    csvBuilder.AppendLine("FileName,ImageID");

                    foreach (var metadata in _parsedMetadata)
                    {
                        csvBuilder.AppendLine($"\"{metadata.FileName}\",\"{metadata.ImageID}\"");
                    }

                    _extractedCsvContent = csvBuilder.ToString();

                    await FileIO.WriteTextAsync(file, _extractedCsvContent);
                    Debug.WriteLine($"DEBUG: Reconstructed CSV exported to: {file.Path}");

                    OutputTextBox.Text = $"CSV exported successfully to:\n{file.Path}";
                    OutputTextBox.Visibility = Visibility.Visible;
                    MetadataDataGrid.Visibility = Visibility.Collapsed;
                }
                catch (Exception ex)
                {
                    OutputTextBox.Text = $"Error exporting CSV: {ex.Message}";
                    Debug.WriteLine($"DEBUG: Error exporting CSV: {ex.Message}");
                    OutputTextBox.Visibility = Visibility.Visible;
                    MetadataDataGrid.Visibility = Visibility.Collapsed;
                }
                OutputTextBox.Text += $"\nCSV export completed in {stopwatch.Elapsed.ToString(@"mm\:ss\.fff")}.\n";
                ResetProgressAndTimer(stopwatch); // Reset UI after completion
            }
            else
            {
                OutputTextBox.Text = "CSV export cancelled.";
                Debug.WriteLine("DEBUG: CSV export cancelled by user.");
                OutputTextBox.Visibility = Visibility.Visible;
                MetadataDataGrid.Visibility = Visibility.Collapsed;
                ResetProgressAndTimer(null); // No stopwatch started, just reset visibility
            }
        }

        /// <summary>
        /// Resets the progress bar and timer UI elements.
        /// </summary>
        /// <param name="stopwatch">The stopwatch to stop and reset.</param>
        private void ResetProgressAndTimer(Stopwatch? stopwatch) // Made stopwatch nullable
        {
            if (stopwatch != null)
            {
                stopwatch.Stop();
            }
            MainProgressBar.IsIndeterminate = false;
            MainProgressBar.Value = 0;
            MainProgressBar.Visibility = Visibility.Collapsed;
            ProgressStatusText.Text = "Ready";
            ProgressStatusText.Visibility = Visibility.Collapsed;
            // Only update TimerText if a stopwatch was provided and stopped, otherwise leave it as "Elapsed: 00:00.000" or similar
            if (stopwatch != null)
            {
                TimerText.Text = $"Elapsed: {stopwatch.Elapsed.ToString(@"mm\:ss\.fff")}";
            }
            TimerContainer.Visibility = Visibility.Collapsed; // Hide the container
            EstimatedTimeRemainingText.Text = "Est. remaining: --:--"; // Reset estimate text
        }
    }
}
