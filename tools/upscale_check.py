"""upscale_check.py - decide whether a big PNG is a genuine high-res render or an
upscale of a smaller capture.

Method: a bilinear/nearest upscale by an integer factor F is (almost) exactly
reproducible by downscaling back by F and upscaling again with the same filter.
So:  recon = upscale(downscale(img, F), F);  if img was upscaled, |img-recon| ~ 0.
A true render keeps real per-pixel detail, so the residual is large.

Also reports the horizontal/vertical high-frequency energy ratio of the big image
vs the small image upscaled (a real 4K render has ~4x the edge energy in absolute
terms, and its spectrum is not truncated).

Usage:
  python upscale_check.py <small.png> <big.png> [factor]
"""
import sys
import numpy as np
from PIL import Image


def load(path):
    im = Image.open(path).convert("RGB")
    return np.asarray(im).astype(np.float64)


def mse(a, b):
    return float(np.mean((a - b) ** 2))


def psnr(a, b, peak=255.0):
    m = mse(a, b)
    if m <= 1e-12:
        return 99.0
    return 10.0 * np.log10((peak ** 2) / m)


def hf_energy(img):
    """Mean absolute horizontal+vertical gradient - a proxy for real detail."""
    gx = np.abs(np.diff(img, axis=1)).mean()
    gy = np.abs(np.diff(img, axis=0)).mean()
    return float((gx + gy) / 2.0)


def main():
    small_path, big_path = sys.argv[1], sys.argv[2]
    factor = int(sys.argv[3]) if len(sys.argv) > 3 else 2

    small = load(small_path)
    big = load(big_path)
    sh, sw = small.shape[:2]
    bh, bw = big.shape[:2]
    print(f"small: {sw}x{sh}   big: {bw}x{bh}   factor requested: {factor}")
    if (bw, bh) != (sw * factor, sh * factor):
        print(f"NOTE: big is not exactly {factor}x small; using F=({bw/sw:.4f},{bh/sh:.4f})")

    # --- test 1: bilinear round-trip ---
    down = np.asarray(Image.fromarray(big.astype(np.uint8)).resize((sw, sh), Image.BILINEAR)).astype(np.float64)
    recon = np.asarray(Image.fromarray(down.astype(np.uint8)).resize((bw, bh), Image.BILINEAR)).astype(np.float64)
    rt_res = np.abs(big - recon)
    print(f"[round-trip bilinear] PSNR={psnr(big, recon):6.2f} dB  mean|err|={rt_res.mean():.3f}  p99|err|={np.percentile(rt_res, 99):.1f}")

    # --- test 2: round-trip nearest ---
    downn = np.asarray(Image.fromarray(big.astype(np.uint8)).resize((sw, sh), Image.NEAREST)).astype(np.float64)
    reconn = np.asarray(Image.fromarray(downn.astype(np.uint8)).resize((bw, bh), Image.NEAREST)).astype(np.float64)
    rtn = np.abs(big - reconn)
    print(f"[round-trip nearest ] PSNR={psnr(big, reconn):6.2f} dB  mean|err|={rtn.mean():.3f}")

    # --- test 3: detail energy of big vs bilinear-upscaled small ---
    up_small = np.asarray(Image.fromarray(small.astype(np.uint8)).resize((bw, bh), Image.BILINEAR)).astype(np.float64)
    e_big = hf_energy(big)
    e_up = hf_energy(up_small)
    e_small = hf_energy(small)
    print(f"[gradient energy   ] big={e_big:7.3f}  small(bilinear up)={e_up:7.3f}  small(native)={e_small:7.3f}")
    print(f"[detail ratio      ] big/upscaled = {e_big / max(e_up, 1e-9):.3f}   (>1.15 => real extra detail)")

    # --- test 4: 2x2 block variance of the big image (an upscale has smooth blocks) ---
    v = big.reshape(bh // factor, factor, bw // factor, factor, 3).transpose(0, 2, 1, 3, 4).reshape(bh // factor, bw // factor, factor * factor * 3)
    var = float(v.var(axis=2).mean())
    print(f"[intra-block var   ] {var:8.3f}   (upscaled image ~0, true render >>0)")

    verdict_fake = rt_res.mean() < 1.0
    print()
    print("VERDICT:", "UPSCALED (not a real %dx%d render)" % (bw, bh) if verdict_fake
          else "has genuine per-pixel detail beyond the small render")


if __name__ == "__main__":
    main()
