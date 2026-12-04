# Release

1. Set the same three-part version in `HePedalCurves.csproj` and `installer/Setup.iss`.
2. Run `bash tools/prepare-release.sh` from the repository. On Windows, compile `installer/Setup.iss` with Inno Setup 6. The installer includes the app and notices prepared in `artifacts/publish`.
3. In `artifacts/release`, generate and sign `SHA256SUMS.txt` for the installer. Use the maintainer's private RSA key matching the public key embedded in the application.

   ```sh
   shasum -a 256 HePedalCurves-Setup-v0.2.0.exe > SHA256SUMS.txt
   openssl dgst -sha256 -sign "$HE_PEDAL_RELEASE_KEY" -out SHA256SUMS.sig SHA256SUMS.txt
   openssl dgst -sha256 -verify ../../assets/UpdatePublicKey.pem -signature SHA256SUMS.sig SHA256SUMS.txt
   ```

4. Keep the legacy installer filename, application ID and settings location so existing installations can update. Publish the installer and both signature files together under the matching stable tag. Report what was tested on real pedals.

The app sends only a normal HTTPS request to GitHub when checking for updates. It keeps controller IDs and calibration in the user's local application data. The sponsor button opens the repository in the default browser. The app and installer exclude vJoy, HidHide, DIView, private keys and runtime user settings.
