"""Keep finger closure from displacing a click or the endpoints of a drag."""
from dataclasses import dataclass
import math

from .controller import PinchState


@dataclass(frozen=True)
class PointerMotion:
    target: tuple[int, int]
    held: bool = False
    reanchor: bool = False
    scale: float = 1.0


class PinchPointerGuard:
    RECOVERY_SECONDS = .12
    DOUBLE_CLICK_RADIUS = 24.0

    def __init__(self, screen, *, pinch_slowdown=0):
        self.screen = screen
        self.pinch_slowdown = pinch_slowdown
        self.double_click_seconds = .5
        self.reset()

    def _bounded(self, target):
        return (max(self.screen.left, min(self.screen.left+self.screen.width-1, round(target[0]))),
                max(self.screen.top, min(self.screen.top+self.screen.height-1, round(target[1]))))

    def reset(self):
        self.anchor = self.anchor_target = None
        self.drag_offset = None
        self.drag_recovery = None
        self.recovery = None
        self.cancel_click_pair()

    def cancel_click_pair(self):
        self.click_position = None
        self.click_target = None
        self.clicked_at = None

    def _update_click_pair(self, target, cursor, measured, pinch_state, now, clicked):
        if self.click_position is not None:
            expired = not 0 <= now-self.clicked_at <= self.double_click_seconds
            left_area = math.dist(cursor, self.click_position) > self.DOUBLE_CLICK_RADIUS
            open_motion = (pinch_state == PinchState.OPEN and not measured.pinch_pressed
                           and not clicked)
            # Watch the raw open-hand target too: a fast move out and back
            # must cancel the pair even when the cursor filter hid it.
            left_target = open_motion and math.dist(target, self.click_target) > self.DOUBLE_CLICK_RADIUS
            other_gesture = open_motion and (measured.scroll_direction or measured.v_sign)
            if (expired or left_area or left_target or other_gesture
                    or not measured.pinch_available
                    or pinch_state in (PinchState.DRAGGING, PinchState.RELEASING)):
                self.cancel_click_pair()
        if clicked:
            position = self.anchor if self.anchor is not None else cursor
            if self.click_position is not None:
                position = self.click_position
            # Only a completed short tap is paired. Starting a drag must keep
            # the point the user aimed at for that particular grab.
            self.anchor = position
            self.click_position, self.click_target, self.clicked_at = position, target, now

    def update(self, target, cursor, measured, pinch_state, now, *, clicked=False):
        self._update_click_pair(target, cursor, measured, pinch_state, now, clicked)
        if pinch_state in (PinchState.DRAGGING, PinchState.RELEASING):
            if self.drag_offset is None:
                origin = self.anchor_target if self.anchor_target is not None else target
                self.drag_offset = tuple(c-t for c,t in zip(cursor, origin))
                self.anchor = self.anchor_target = self.recovery = self.drag_recovery = None
                return PointerMotion(self._bounded(tuple(t+o for t,o in zip(target,self.drag_offset))),
                                     held=True, reanchor=True)
            proposed = tuple(t+o for t, o in zip(target, self.drag_offset))
            return PointerMotion(self._bounded(proposed))

        if pinch_state == PinchState.PENDING or (measured.pinch_available and measured.pinch_pressed):
            first = self.anchor is None
            if first:
                self.anchor = cursor
                self.anchor_target = target
            self.recovery = self.drag_recovery = None
            return PointerMotion(self.anchor, held=True, reanchor=first)

        if self.drag_offset is not None:
            self.drag_offset = None
            self.drag_recovery = (target, tuple(c-t for c,t in zip(cursor,target)), 0.)
            return PointerMotion(cursor, held=True, reanchor=True)

        if self.anchor is not None:
            position = self.anchor
            self.recovery = (now, (position[0]-target[0], position[1]-target[1]))
            self.anchor = self.anchor_target = None
            return PointerMotion(position, held=True, reanchor=True)

        if self.recovery is not None:
            started, offset = self.recovery
            weight = max(0.0, 1.0-(now-started)/self.RECOVERY_SECONDS)
            if weight:
                target = self._bounded(tuple(t+o*weight for t, o in zip(target, offset)))
            else:
                self.recovery = None
        if self.drag_recovery is not None:
            start, offset, travel = self.drag_recovery
            travel = max(travel, math.dist(target, start))
            # Recover the absolute mapping only as the user actually moves.
            weight = max(0., 1.-travel/max(1., 3.*math.hypot(*offset)))
            self.drag_recovery = (start, offset, travel) if weight else None
            target = self._bounded(tuple(t+o*weight for t,o in zip(target,offset)))
        scale = 1.0
        if measured.pinch_available and measured.pinch_ready:
            if self.pinch_slowdown == 100:
                return PointerMotion(cursor, held=True, reanchor=True)
            scale = (100 - self.pinch_slowdown) / 100
        return PointerMotion(target, scale=scale)
