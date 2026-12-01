#!/usr/bin/env python3
"""Calibrate the headset's world-facing camera against the head pose.

Input: one session folder written by the app's Diagnostics > Calibrate camera (frame_NNN.jpg + poses.jsonl, head poses in
Unity world space). The checkerboard (tools/calibration/checkerboard.html) must not move during the session.

Steps:
  1. checkerboard corners in every frame (OpenCV findChessboardCornersSB);
  2. intrinsics and lens distortion (calibrateCamera);
  3. board pose in each frame (solvePnP);
  4. camera-to-head transform from the head poses (calibrateHandEye, the board fixed in the world);
  5. check: the board's corners carried into the world through head pose and camera-to-head should land on the same
     spot in every frame; reported as spread (mm) and as reprojection error (px) of the averaged board.

Conventions in the output (camera_calibration.json):
  * intrinsics in OpenCV pixels (origin top-left, x right, y down) for the saved image size;
  * camera_to_head in Unity's head frame (x right, y up, z forward, left-handed): a point p in the camera's Unity frame is
    head_rotation_of_camera * p + head_position_of_camera; a camera-frame point in OpenCV axes is (x, -y, z) of it.

Needs OpenCV 4 (tools/requirements-calibration.txt; the 5.x Python bindings have no calibrateHandEye).

Usage:
  adb pull /sdcard/Android/data/com.mrtwin.inspector/files/calibration work/calibration
  .venv/bin/python tools/calibrate_camera.py work/calibration/<session> --square-mm 31.5
"""
import argparse
import json
import math
import pathlib
import sys

import cv2
import numpy as np

S = np.diag([1.0, -1.0, 1.0])  # Unity (y up, left-handed) <-> right-handed with y down, same as OpenCV's camera axes


def quaternion_to_matrix(q):
    x, y, z, w = q
    return np.array([
        [1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w)],
        [2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w)],
        [2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)],
    ])


def matrix_to_quaternion(m):
    trace = m[0, 0] + m[1, 1] + m[2, 2]
    if trace > 0:
        s = math.sqrt(trace + 1.0) * 2
        w, x, y, z = 0.25 * s, (m[2, 1] - m[1, 2]) / s, (m[0, 2] - m[2, 0]) / s, (m[1, 0] - m[0, 1]) / s
    elif m[0, 0] > m[1, 1] and m[0, 0] > m[2, 2]:
        s = math.sqrt(1.0 + m[0, 0] - m[1, 1] - m[2, 2]) * 2
        w, x, y, z = (m[2, 1] - m[1, 2]) / s, 0.25 * s, (m[0, 1] + m[1, 0]) / s, (m[0, 2] + m[2, 0]) / s
    elif m[1, 1] > m[2, 2]:
        s = math.sqrt(1.0 + m[1, 1] - m[0, 0] - m[2, 2]) * 2
        w, x, y, z = (m[0, 2] - m[2, 0]) / s, (m[0, 1] + m[1, 0]) / s, 0.25 * s, (m[1, 2] + m[2, 1]) / s
    else:
        s = math.sqrt(1.0 + m[2, 2] - m[0, 0] - m[1, 1]) * 2
        w, x, y, z = (m[1, 0] - m[0, 1]) / s, (m[0, 2] + m[2, 0]) / s, (m[1, 2] + m[2, 1]) / s, 0.25 * s
    return [x, y, z, w]


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("session", type=pathlib.Path)
    parser.add_argument("--square-mm", type=float, required=True, help="measured side of one square on the screen")
    parser.add_argument("--columns", type=int, default=9, help="inner corners across (10 squares -> 9)")
    parser.add_argument("--rows", type=int, default=6, help="inner corners down (7 squares -> 6)")
    parser.add_argument("--out", type=pathlib.Path, help="default: <session>/camera_calibration.json")
    parser.add_argument("--debug", action="store_true", help="save detected corners as debug_*.jpg")
    args = parser.parse_args()

    poses = [json.loads(line) for line in (args.session / "poses.jsonl").read_text().splitlines() if line.strip()]
    if not poses:
        sys.exit("no frames in poses.jsonl")
    if any(p.get("mirrored") for p in poses) or any(p.get("rotation", 0) for p in poses):
        print("warning: frames are mirrored or rotated; check the image orientation before using the result")

    pattern = (args.columns, args.rows)
    board = np.zeros((args.columns * args.rows, 3), np.float32)
    board[:, :2] = np.mgrid[0:args.columns, 0:args.rows].T.reshape(-1, 2) * args.square_mm / 1000.0

    image_points, object_points, used, size = [], [], [], None
    for pose in poses:
        image = cv2.imread(str(args.session / pose["frame"]), cv2.IMREAD_GRAYSCALE)
        if image is None:
            print(f"{pose['frame']}: unreadable")
            continue
        size = image.shape[::-1]
        found, corners = cv2.findChessboardCornersSB(image, pattern, flags=cv2.CALIB_CB_EXHAUSTIVE | cv2.CALIB_CB_ACCURACY)
        print(f"{pose['frame']}: {'board' if found else 'no board'}")
        if not found:
            continue
        image_points.append(corners.astype(np.float32))
        object_points.append(board)
        used.append(pose)
        if args.debug:
            colour = cv2.cvtColor(image, cv2.COLOR_GRAY2BGR)
            cv2.drawChessboardCorners(colour, pattern, corners, True)
            cv2.imwrite(str(args.session / ("debug_" + pose["frame"])), colour)
    if len(used) < 8:
        sys.exit(f"only {len(used)} frames with the board; need at least 8 (better 20) from different angles")

    rms, K, dist, rvecs, tvecs = cv2.calibrateCamera(object_points, image_points, size, None, None)
    print(f"\nintrinsics from {len(used)} frames: reprojection RMS {rms:.3f} px")
    print(f"fx {K[0,0]:.1f} fy {K[1,1]:.1f} cx {K[0,2]:.1f} cy {K[1,2]:.1f} dist {np.round(dist.ravel(), 4).tolist()}")
    fov_x = 2 * math.degrees(math.atan(size[0] / 2 / K[0, 0]))
    fov_y = 2 * math.degrees(math.atan(size[1] / 2 / K[1, 1]))
    print(f"field of view {fov_x:.1f} x {fov_y:.1f} deg")

    # Head poses into the right-handed frame (flip y), board poses from solvePnP.
    head_r, head_t, board_r, board_t = [], [], [], []
    for pose, rvec, tvec in zip(used, rvecs, tvecs):
        r = S @ quaternion_to_matrix(pose["head_rotation"]) @ S
        head_r.append(r)
        head_t.append(S @ np.array(pose["head_position"]))
        board_r.append(cv2.Rodrigues(rvec)[0])
        board_t.append(tvec.ravel())

    results = {}
    for name, method in [("park", cv2.CALIB_HAND_EYE_PARK), ("tsai", cv2.CALIB_HAND_EYE_TSAI), ("daniilidis", cv2.CALIB_HAND_EYE_DANIILIDIS)]:
        r_hc, t_hc = cv2.calibrateHandEye(head_r, head_t, board_r, board_t, method=method)
        t_hc = t_hc.ravel()
        world = []
        for rh, th, rb, tb in zip(head_r, head_t, board_r, board_t):
            cam = (rb @ board.T).T + tb
            world.append((rh @ (r_hc @ cam.T + t_hc[:, None])).T + th)
        world = np.array(world)
        mean = world.mean(axis=0)
        spread = float(np.sqrt(((world - mean) ** 2).sum(axis=2).mean()) * 1000)
        errors = []
        for rh, th, points in zip(head_r, head_t, image_points):
            cam = (r_hc.T @ (rh.T @ (mean - th).T - t_hc[:, None])).T
            projected, _ = cv2.projectPoints(cam, np.zeros(3), np.zeros(3), K, dist)
            errors.append(np.linalg.norm(projected.reshape(-1, 2) - points.reshape(-1, 2), axis=1))
        reprojection = float(np.sqrt(np.mean(np.concatenate(errors) ** 2)))
        results[name] = (spread, reprojection, r_hc, t_hc)
        print(f"hand-eye {name:10s}: board spread {spread:6.1f} mm, reprojection {reprojection:6.1f} px, "
              f"camera at {np.round(S @ t_hc * 100, 1).tolist()} cm from head (Unity axes)")

    best = min(results, key=lambda k: results[k][1])
    spread, reprojection, r_hc, t_hc = results[best]
    rotation = S @ r_hc @ S
    position = S @ t_hc
    yaw_pitch = np.degrees([math.atan2(rotation[0, 2], rotation[2, 2]), math.asin(-np.clip(rotation[1, 2], -1, 1))])
    print(f"\nusing {best}: camera {np.round(position * 100, 1).tolist()} cm from the head centre, "
          f"optical axis yaw {yaw_pitch[0]:.1f} deg, pitch {yaw_pitch[1]:.1f} deg")
    verdict = "good" if reprojection < 8 else "usable" if reprojection < 20 else "poor: capture again with more varied angles"
    print(f"world reprojection {reprojection:.1f} px -> {verdict}")

    out = args.out or args.session / "camera_calibration.json"
    out.write_text(json.dumps({
        "camera": used[0].get("camera"),
        "width": size[0], "height": size[1],
        "fx": K[0, 0], "fy": K[1, 1], "cx": K[0, 2], "cy": K[1, 2],
        "distortion": dist.ravel().tolist(),
        "camera_to_head_position": position.tolist(),
        "camera_to_head_rotation": matrix_to_quaternion(rotation),
        "frames": len(used), "intrinsic_rms_px": rms,
        "world_reprojection_px": reprojection, "board_spread_mm": spread, "hand_eye_method": best,
        "square_mm": args.square_mm,
    }, indent=2))
    print(f"\nwrote {out}")
    print("push: adb push", out, "/sdcard/Android/data/com.mrtwin.inspector/files/calibration/camera.json")


if __name__ == "__main__":
    main()
