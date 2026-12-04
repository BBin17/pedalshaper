# Release

1. Set the same three-part version in `HePedalCurves.csproj` and `installer/Setup.iss`.
2. Run `bash tools/prepare-release.sh` from the repository. On Windows, compile `installer/Setup.iss` with Inno Setup 6. The installer includes the app and notices prepared in `artifacts/publish`.
3. In `artifacts/release`, generate and sign `SHA256SUMS.txt` for the installer. Use the maintainer's private RSA key matching the public key embedded in the application.

   ```sh
   shasum -a 256 HePedalCurves-Setup-v0.2.0.exe > SHA256SUMS.txt
   openssl dgst -sha256 -sign "$HE_PEDAL_RELEASE_KEY" -out SHA256SUMS.sig SHA256SUMS.txt
   openssl dgst -sha256 -verify ../../assets/UpdatePublicKey.pem -signature SHA256SUMS.sig SHA256SUMS.txt
   ```

4. Keep the legacy installer filename, application ID and settings location so existing installations can update. Publish the same installer, checksum manifest and signature under the matching stable tag on GitHub and the [Gitee download mirror](https://gitee.com/bbin17/pedalshaper-updates/releases). Download the three files anonymously from each source and verify the signature and installer checksum. Report what was tested on real pedals.

The app checks GitHub first and uses Gitee as a fallback. It keeps controller IDs and calibration in the user's local application data. The sponsor dialog uses the two image resources embedded in the application. The release script verifies the pinned upstream signed vJoy and HidHide installers before embedding them. Setup runs them only if Prepare game output is selected and the respective driver is missing. The app and installer exclude DIView, private keys and runtime user settings.
