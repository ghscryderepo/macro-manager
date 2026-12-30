"""Merge this with an existing CIRCUITPY/boot.py if one is already present."""
import usb_cdc

usb_cdc.enable(console=True, data=True)
