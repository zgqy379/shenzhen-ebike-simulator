# Third-Party Notices

## Stability AI — Stable Fast 3D

**Powered by Stability AI**

This Stability AI Model is licensed under the Stability AI Community License, Copyright © Stability AI Ltd. All Rights Reserved.

Used in this repository for the M0 delivery-rider insulated box (`Delivery_Box_SF3D.obj`, `DeliveryBox_BaseColor.png`, `DeliveryBox_Normal.png`, `EBDetail_DeliveryBox.mat`), generated on 2026-12-17 via the official `stabilityai/stable-fast-3d` Hugging Face Space from project-owned concept art (`资产/图生3D/input/delivery_box_raw.png`). The model was modified: mesh scaled to scooter rack coordinates, exported to OBJ, textures extracted as 1024×1024 PNG, and packaged as a Unity URP/Lit material.

A copy of the Stability AI Community License is included at `资产/图生3D/LICENSE_stability_community.md` and distributed with the game build as `StreamingAssets/THIRD_PARTY_NOTICES.txt`. Contact/entity: individual project under US$1,000,000 annual revenue; if that threshold is exceeded, an enterprise license from Stability AI is required.

Also used for the Web build: `web/showcase/assets/models/scooter_sf3d_8k.glb` (electric scooter prop, generated 2026-12-17 on the same Space from `资产/图生3D/input/scooter_1024.png`, Draco-compressed for Web). Both Web GLBs are decoded with Google Draco (`web/showcase/vendor/jsm/libs/draco/`, Apache License 2.0) via three.js `DRACOLoader` (MIT).