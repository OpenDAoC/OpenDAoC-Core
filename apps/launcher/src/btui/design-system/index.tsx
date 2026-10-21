import type {
  ButtonHTMLAttributes,
  CSSProperties,
  ElementType,
  ForwardedRef,
  HTMLAttributes,
  InputHTMLAttributes,
  ReactElement,
  ReactNode,
  Ref,
  TextareaHTMLAttributes,
} from "react";
import { forwardRef } from "react";
import { Menu, MenuButton, MenuItem, MenuItems } from "@headlessui/react";
import Tooltip from "rc-tooltip";
import "../components/tooltip.css";
import type { AuthStatus } from "../../hooks/usePlayerInfo";
import type { WindowType } from "../../util";
import { isCompanionWindow } from "../../http/http";
import BTUIWindow from "../components/BTUIWindow";
import BTInput from "../components/BTInput";

const cx = (...classes: Array<string | false | null | undefined>) =>
  classes.filter(Boolean).join(" ");

export const BT_WINDOW_BACKGROUND_CLASS = {
  none: "",
  primary: "bg_152p",
  craft: "bg_craft_enhance",
} as const;

export type BTWindowBackground = keyof typeof BT_WINDOW_BACKGROUND_CLASS;
export type BTWindowInset = "none" | "map";

export const BT_PRIMARY_WINDOW_SOURCE_SIZE = {
  Width: 1000,
  Height: 657,
} as const;

const BT_WINDOW_INSET_CLASS: Record<BTWindowInset, string> = {
  none: "",
  map: "pl-[20px] pr-[20px] pt-[16px]",
};

type BTRightEdgeOverlay =
  | boolean
  | {
      width?: number;
      sourceWidth?: number;
      sourceHeight?: number;
      imageUrl?: string;
    };

export interface BTUIScreenShellProps extends HTMLAttributes<HTMLDivElement> {
  children: ReactNode;
  contentClassName?: string;
  inset?: BTWindowInset;
  rightEdgeOverlay?: BTRightEdgeOverlay;
  width?: number;
  height?: number;
}

export function BTUIScreenShell({
  children,
  className,
  contentClassName,
  inset = "none",
  rightEdgeOverlay = false,
  width,
  height,
  style,
  ...props
}: BTUIScreenShellProps) {
  const overlayOptions =
    typeof rightEdgeOverlay === "object" ? rightEdgeOverlay : {};
  const shouldRenderOverlay = Boolean(rightEdgeOverlay);
  const overlayWidth = overlayOptions.width ?? 20;
  const overlaySourceWidth =
    overlayOptions.sourceWidth ?? BT_PRIMARY_WINDOW_SOURCE_SIZE.Width;
  const overlaySourceHeight =
    overlayOptions.sourceHeight ?? BT_PRIMARY_WINDOW_SOURCE_SIZE.Height;
  const overlayImageUrl = overlayOptions.imageUrl ?? "/client/bg_152pn.webp";

  return (
    <div
      {...props}
      className={cx(
        "ysabeau relative box-border h-full min-h-0 min-w-0 w-full select-none overflow-hidden text-white",
        className,
      )}
      style={{
        width: width ? `${width}px` : undefined,
        height: height ? `${height}px` : undefined,
        boxSizing: "border-box",
        ...style,
      }}
    >
      {shouldRenderOverlay && (
        <div
          className="pointer-events-none absolute bottom-0 right-0 top-0 z-50"
          style={{
            width: `${overlayWidth}px`,
            backgroundImage: `url(${overlayImageUrl})`,
            backgroundPosition: "right top",
            backgroundSize: `${overlaySourceWidth}px ${overlaySourceHeight}px`,
            backgroundRepeat: "no-repeat",
          }}
        />
      )}
      <div
        className={cx(
          "relative box-border h-full min-h-0 min-w-0 w-full overflow-hidden",
          BT_WINDOW_INSET_CLASS[inset],
          contentClassName,
        )}
      >
        {children}
      </div>
    </div>
  );
}

export interface BTWindowShellProps {
  authStatus?: AuthStatus;
  background?: BTWindowBackground;
  children: ReactNode;
  containerClassName?: string;
  contentClassName?: string;
  height: number;
  inset?: BTWindowInset;
  onBeforeClose?: () => void | Promise<void>;
  onWebsocketMessage?: (message: any) => void;
  parentSizes?: number;
  rightEdgeOverlay?: BTRightEdgeOverlay;
  shellClassName?: string;
  alwaysShowContent?: boolean;
  showDragHandle?: boolean;
  showDefaultCloseButton?: boolean;
  showResizeHandle?: boolean;
  showCornerIcons?: boolean;
  stickyInputFocus?: boolean;
  style?: CSSProperties;
  type: WindowType;
  width: number;
}

export function BTWindowShell({
  authStatus,
  background = "primary",
  children,
  containerClassName,
  contentClassName,
  height,
  inset = "none",
  onBeforeClose,
  onWebsocketMessage,
  parentSizes,
  rightEdgeOverlay,
  shellClassName,
  alwaysShowContent,
  showDragHandle,
  showDefaultCloseButton,
  showResizeHandle,
  showCornerIcons,
  stickyInputFocus,
  style,
  type,
  width,
}: BTWindowShellProps) {
  return (
    <BTUIWindow
      authStatus={authStatus}
      parentSizes={parentSizes}
      width={width}
      height={height}
      type={type}
      onBeforeClose={onBeforeClose}
      onWebsocketMessage={onWebsocketMessage}
      stickyInputFocus={stickyInputFocus}
      alwaysShowContent={alwaysShowContent}
      showDragHandle={showDragHandle}
      showDefaultCloseButton={showDefaultCloseButton}
      showResizeHandle={showResizeHandle}
      showCornerIcons={showCornerIcons}
      containerClassName={cx(
        BT_WINDOW_BACKGROUND_CLASS[background],
        containerClassName,
      )}
      style={{
        width: `${width}px`,
        height: `${height}px`,
        ...style,
      }}
    >
      <BTUIScreenShell
        width={width}
        height={height}
        inset={inset}
        className={shellClassName}
        contentClassName={contentClassName}
        rightEdgeOverlay={rightEdgeOverlay}
      >
        {children}
      </BTUIScreenShell>
    </BTUIWindow>
  );
}

export interface BTPanelProps extends HTMLAttributes<HTMLDivElement> {
  interactive?: boolean;
  selected?: boolean;
  variant?: "panel" | "subpanel" | "hero" | "framed" | "embedded";
}

const framedSurfaceClasses = cx(
  "rounded-none bg-neutral-950 text-left shadow-[0_8px_18px_rgba(0,0,0,0.55)] backdrop-blur-0",
  !isCompanionWindow && "border border-[#4a4540]/45",
);

const embeddedSurfaceClasses = cx(
  "rounded-none border-0 bg-transparent shadow-none backdrop-blur-0",
);

export function BTPanel({
  children,
  className,
  interactive = false,
  selected = false,
  variant = "panel",
  ...props
}: BTPanelProps) {
  return (
    <div
      {...props}
      className={cx(
        variant === "framed"
          ? framedSurfaceClasses
          : variant === "embedded"
            ? embeddedSurfaceClasses
            : variant === "subpanel"
              ? "lfg-subpanel"
              : "lfg-panel",
        variant === "hero" && "lfg-hero-panel",
        interactive && "lfg-reference-row-interactive",
        selected && "border-[#7a674e]/70 bg-neutral-900/70",
        className,
      )}
    >
      {children}
    </div>
  );
}

export interface BTHeaderBarProps extends HTMLAttributes<HTMLDivElement> {
  surface?: "solid" | "transparent";
}

export function BTHeaderBar({
  children,
  className,
  surface = "solid",
  ...props
}: BTHeaderBarProps) {
  return (
    <div
      {...props}
      className={cx(
        "flex h-[34px] shrink-0 items-center justify-between px-3",
        !isCompanionWindow && "border-b border-neutral-800",
        surface === "solid" ? "bg-black" : "bg-transparent",
        className,
      )}
    >
      {children}
    </div>
  );
}

export function BTHeaderButton({
  children,
  className,
  ...props
}: ButtonHTMLAttributes<HTMLButtonElement>) {
  return (
    <button
      {...props}
      className={cx(
        "ysabeauBold min-w-0 text-left text-sm leading-none text-btgold transition-colors hover:text-yellow-100 disabled:text-neutral-500",
        className,
      )}
    >
      {children}
    </button>
  );
}

export function BTHeaderTitle({
  children,
  className,
  ...props
}: HTMLAttributes<HTMLDivElement>) {
  return (
    <div
      {...props}
      className={cx(
        "ysabeauBold min-w-0 truncate text-sm leading-none text-neutral-100",
        className,
      )}
    >
      {children}
    </div>
  );
}

export type TextVariant =
  | "body"
  | "bodyBold"
  | "title"
  | "titleLarge"
  | "label"
  | "caption"
  | "value";

export type TextTone =
  | "default"
  | "gold"
  | "muted"
  | "subtle"
  | "success"
  | "danger"
  | "warning"
  | "purple"
  | "white";

export interface TextProps extends HTMLAttributes<HTMLElement> {
  as?: ElementType;
  tone?: TextTone;
  truncate?: boolean;
  variant?: TextVariant;
}

export type BTTextSize =
  | "text-xs"
  | "text-sm"
  | "text-base"
  | "text-lg"
  | "text-xl"
  | "text-2xl"
  | "text-3xl"
  | "text-4xl"
  | "text-5xl"
  | "text-6xl"
  | "text-7xl"
  | "text-8xl"
  | "text-9xl";

export type BTTooltipPlacement = "top" | "bottom" | "left" | "right";

/** The BTUI tooltip surface. Shared so the overlay window draws the same box. */
export const BT_TOOLTIP_SURFACE_CLASS =
  "border border-neutral-700/70 bg-black/95 px-[9px] py-[6px] text-[13px] leading-[16px] text-neutral-300 shadow-[0_8px_18px_rgba(0,0,0,0.55)]";

// Keep every tooltip inside the window instead of letting it hang off an edge.
//
// rc-tooltip's stock `top`/`bottom` config is `{ shiftX: 64, adjustY: 1 }`, and
// that 64 is not a shift budget — it is a threshold that gives the shift *back*:
// having slid the tooltip inside, useAlign undoes part of it whenever the
// trigger itself sits within 64px of that edge, so a control in the corner of a
// BTUI window (the map's settings button is 8px from the left) keeps a tooltip
// that overhangs. A BTUI window is sized exactly to its frame and clips
// anything outside it, so the overhang is simply lost.
//
// `shiftX: true` makes the shift unbounded, which zeroes that threshold and
// keeps the full correction. This replaces `overflow` wholesale — useAlign
// shallow-merges `align` over the placement — while `points` and `offset` still
// come from the placement.
const BT_TOOLTIP_ALIGN = {
  overflow: { adjustX: 1, adjustY: 1, shiftX: true, shiftY: true },
};

/**
 * Wraps `children` in the shared BTUI hover tooltip. The child must be a single
 * element that can receive a ref (a DOM element or ref-forwarding component).
 */
export function BTTooltip({
  children,
  tooltip,
  placement = "top",
}: {
  children: ReactElement;
  tooltip: ReactNode;
  placement?: BTTooltipPlacement;
}) {
  // Tips are routinely computed, so an absent one has to mean "no tooltip"
  // rather than an empty box on hover.
  if (tooltip == null || tooltip === "" || tooltip === false) return children;

  return (
    <Tooltip
      align={BT_TOOLTIP_ALIGN}
      overlayClassName="pop-in pointer-events-none"
      destroyTooltipOnHide={true}
      placement={placement}
      trigger={["hover"]}
      overlay={<div className={BT_TOOLTIP_SURFACE_CLASS}>{tooltip}</div>}
    >
      {children}
    </Tooltip>
  );
}

export interface BTTooltipTargetProps {
  tooltip?: ReactNode;
  tooltipPlacement?: BTTooltipPlacement;
}

/**
 * Shared `tooltip` / `title` handling for the primitives. A native
 * `title` is drawn by the OS: it ignores BTUI styling, and in the in-game CEF
 * host it is a real window the compositor keeps on screen, which pushes a
 * window sitting against a screen edge inward. So `title` is promoted into the
 * styled tooltip and never reaches the DOM — and a string tip supplies the
 * accessible name an icon-only button would otherwise lose along with it.
 */
function resolveTooltip({
  ariaLabel,
  disabled,
  fullWidth,
  placement,
  title,
  tooltip,
}: {
  ariaLabel?: string;
  disabled?: boolean;
  fullWidth?: boolean;
  placement: BTTooltipPlacement;
  title?: string;
  tooltip?: ReactNode;
}) {
  const tip = tooltip ?? title;
  const hasTip = tip != null && tip !== "";

  return {
    ariaLabel:
      ariaLabel ?? (typeof tip === "string" && tip !== "" ? tip : undefined),
    wrap: (button: ReactElement) => {
      if (!hasTip) return button;

      return (
        <BTTooltip tooltip={tip} placement={placement}>
          {/* A disabled button fires no mouse events in Chromium, so a tooltip
              explaining why it is disabled would never show. Only then does the
              hover need its own element. */}
          {disabled ? (
            <span className={fullWidth ? "block w-full" : "inline-block"}>
              {button}
            </span>
          ) : (
            button
          )}
        </BTTooltip>
      );
    },
  };
}

export interface BTTextProps extends Omit<TextProps, "variant"> {
  bold?: boolean;
  size?: BTTextSize;
  tooltip?: ReactNode;
  tooltipPlacement?: BTTooltipPlacement;
}

const TEXT_VARIANT_CLASS: Record<TextVariant, string> = {
  body: "text-[12px] leading-[14px]",
  bodyBold: "ysabeauBold text-[12px] leading-[14px]",
  title: "ysabeauBold text-[15px] leading-[17px]",
  titleLarge: "ysabeauBold text-[18px] leading-[20px]",
  label: "text-[10px] uppercase tracking-[0.08em] leading-[12px]",
  caption: "text-[10px] leading-[12px]",
  value: "ysabeauBold text-[11px] leading-[13px]",
};

const TEXT_TONE_CLASS: Record<TextTone, string> = {
  default: "text-neutral-100",
  gold: "text-btgold",
  muted: "text-neutral-400",
  subtle: "text-neutral-500",
  success: "text-[#b8d39b]",
  danger: "text-red-400",
  warning: "text-[#e4c665]",
  purple: "text-purple-200",
  white: "text-white",
};

export function Text({
  as: Component = "span",
  children,
  className,
  tone,
  truncate = false,
  variant = "body",
  ...props
}: TextProps) {
  return (
    <Component
      {...props}
      className={cx(
        "min-w-0",
        TEXT_VARIANT_CLASS[variant],
        tone && TEXT_TONE_CLASS[tone],
        truncate && "truncate",
        className,
      )}
    >
      {children}
    </Component>
  );
}

const BT_TEXT_SIZE_CLASS: Record<BTTextSize, string> = {
  "text-xs": "text-xs",
  "text-sm": "text-sm",
  "text-base": "text-base",
  "text-lg": "text-lg",
  "text-xl": "text-xl",
  "text-2xl": "text-2xl",
  "text-3xl": "text-3xl",
  "text-4xl": "text-4xl",
  "text-5xl": "text-5xl",
  "text-6xl": "text-6xl",
  "text-7xl": "text-7xl",
  "text-8xl": "text-8xl",
  "text-9xl": "text-9xl",
};

export function BTText({
  as: Component = "span",
  bold = false,
  children,
  className,
  size = "text-base",
  title,
  tone,
  tooltip,
  tooltipPlacement = "top",
  truncate = false,
  ...props
}: BTTextProps) {
  const tip = tooltip ?? title;

  const element = (
    <Component
      {...props}
      className={cx(
        "min-w-0",
        bold && "ysabeauBold",
        BT_TEXT_SIZE_CLASS[size],
        tone && TEXT_TONE_CLASS[tone],
        truncate && "truncate",
        className,
      )}
    >
      {children}
    </Component>
  );

  if (tip == null || tip === "") return element;

  return (
    <BTTooltip tooltip={tip} placement={tooltipPlacement}>
      {element}
    </BTTooltip>
  );
}

export interface BTIconButtonProps
  extends ButtonHTMLAttributes<HTMLButtonElement>,
    BTTooltipTargetProps {
  selected?: boolean;
  surface?: "flat" | "ghost";
}

export function BTIconButton({
  "aria-label": ariaLabel,
  children,
  className,
  selected = false,
  surface = "flat",
  title,
  tooltip,
  tooltipPlacement = "top",
  ...props
}: BTIconButtonProps) {
  const tip = resolveTooltip({
    ariaLabel,
    disabled: props.disabled,
    placement: tooltipPlacement,
    title,
    tooltip,
  });

  return tip.wrap(
    <button
      {...props}
      aria-label={tip.ariaLabel}
      className={cx(
        "inline-grid h-[28px] w-[30px] place-items-center rounded-none text-neutral-400 transition-colors focus:outline-none focus-visible:shadow-[inset_0_0_0_1px_rgba(226,191,129,0.78)] disabled:cursor-default disabled:opacity-45",
        surface === "flat"
          ? isCompanionWindow
            ? "border-0 bg-black/75 hover:bg-neutral-900 hover:text-white"
            : "border-0 border-l border-neutral-700/90 bg-black/75 hover:bg-neutral-900 hover:text-white"
          : "border-0 bg-transparent hover:text-white",
        selected && "bg-neutral-900 text-white",
        className,
      )}
    >
      {children}
    </button>,
  );
}

export interface BTContentWellProps extends HTMLAttributes<HTMLDivElement> {
  surface?: "solid" | "embedded";
}

export function BTContentWell({
  children,
  className,
  surface = "solid",
  ...props
}: BTContentWellProps) {
  return (
    <div
      {...props}
      className={cx(
        "min-h-0 overflow-hidden text-left",
        !isCompanionWindow && "border",
        surface === "solid"
          ? "border-neutral-900 bg-neutral-950/90"
          : "border-[#262626]/70 bg-black/10",
        className,
      )}
    >
      {children}
    </div>
  );
}

export function BTDataCard({
  children,
  className,
  ...props
}: HTMLAttributes<HTMLDivElement>) {
  return (
    <div
      {...props}
      className={cx(
        !isCompanionWindow && "border",
        "border-neutral-900/95 bg-black/55",
        className,
      )}
    >
      {children}
    </div>
  );
}

export function BTDataCardHeader({
  children,
  className,
  ...props
}: HTMLAttributes<HTMLDivElement>) {
  return (
    <div
      {...props}
      className={cx(
        "flex items-start justify-between bg-neutral-900/70 px-3 pb-1.5 pt-2.5",
        !isCompanionWindow && "border-b border-neutral-900/95",
        className,
      )}
    >
      {children}
    </div>
  );
}

export function BTEmptyState({
  children,
  className,
  ...props
}: HTMLAttributes<HTMLDivElement>) {
  return (
    <div
      {...props}
      className={cx(
        "flex items-center justify-center px-4 text-center text-sm text-neutral-500",
        className,
      )}
    >
      {children}
    </div>
  );
}

type BTButtonNativeType = NonNullable<
  ButtonHTMLAttributes<HTMLButtonElement>["type"]
>;

export interface BTButtonProps
  extends Omit<ButtonHTMLAttributes<HTMLButtonElement>, "type">,
    BTTooltipTargetProps {
  active?: boolean;
  colorScheme?: "default" | "yellow";
  fullWidth?: boolean;
  icon?: ReactNode | string;
  iconPosition?: "start" | "end";
  size?: "default" | "compact" | "large";
  sizing?: "normal" | "icon";
  surface?: "default" | "flat" | "ghost";
  type?: BTButtonNativeType | "icon";
  variant?: "primary" | "secondary" | "toolbar" | "action" | "danger";
}

export function BTButton({
  active = false,
  "aria-label": ariaLabel,
  colorScheme = "default",
  children,
  className,
  fullWidth = false,
  icon,
  iconPosition = "start",
  size = "default",
  sizing = "normal",
  surface = "default",
  title,
  tooltip,
  tooltipPlacement = "top",
  type = "button",
  variant = "action",
  ...props
}: BTButtonProps) {
  const iconOnly = sizing === "icon" || type === "icon";
  const buttonType: BTButtonNativeType = type === "icon" ? "button" : type;
  const tip = resolveTooltip({
    ariaLabel,
    disabled: props.disabled,
    fullWidth,
    placement: tooltipPlacement,
    title,
    tooltip,
  });
  // A button with a visible label already has its accessible name; only an
  // icon-only one needs the tip promoted into `aria-label`.
  const buttonAriaLabel = iconOnly ? tip.ariaLabel : ariaLabel;
  const renderedIcon =
    typeof icon === "string" ? (
      <img className="btui-button-icon" src={icon} alt="" />
    ) : icon ? (
      <span className="btui-button-icon inline-flex items-center justify-center">
        {icon}
      </span>
    ) : null;

  if (surface !== "default") {
    return tip.wrap(
      <button
        {...props}
        aria-label={buttonAriaLabel}
        type={buttonType}
        className={cx(
          "inline-flex items-center justify-center gap-[6px] rounded-none text-[13px] font-semibold leading-none transition-colors disabled:cursor-not-allowed disabled:opacity-45",
          iconOnly
            ? "min-h-[32px] min-w-[32px] px-0"
            : "min-h-[24px] min-w-[64px] px-[10px]",
          surface === "ghost"
            ? "border-0 bg-transparent text-neutral-300 hover:text-white"
            : isCompanionWindow
              ? "border border-[#242424] bg-black/80 text-neutral-200 hover:border-[#3a3a3a] hover:bg-neutral-900"
              : "border border-neutral-700/90 bg-black/80 text-neutral-200 hover:border-neutral-500 hover:bg-neutral-900",
          variant === "primary" &&
            surface !== "ghost" &&
            "border-[#6d5740]/90 text-btgold hover:border-[#9a7b48]",
          variant === "danger" &&
            surface !== "ghost" &&
            "border-red-900/80 text-red-300 hover:border-red-700 hover:bg-[#1c0808]",
          colorScheme === "yellow" &&
            (surface === "ghost"
              ? "text-[#d4b56d] hover:text-[#fff0bf]"
              : "border-[#8d6821]/95 bg-[#261706]/90 text-[#f0d58c] hover:border-[#d3a13d] hover:bg-[#3b2408] hover:text-[#fff1c1]"),
          className,
        )}
      >
        {iconOnly ? (renderedIcon ?? children) : children}
      </button>,
    );
  }

  return tip.wrap(
    <button
      {...props}
      aria-label={buttonAriaLabel}
      type={buttonType}
      className={cx(
        "btui-button",
        active && "btui-button-active",
        fullWidth && "btui-button-full",
        size === "compact" && "btui-button-compact",
        size === "large" && "btui-button-large",
        iconOnly && "btui-button-icon-variant",
        colorScheme === "yellow" && "btui-button-yellow",
        variant === "primary" && "btui-button-primary",
        variant === "secondary" && "btui-button-secondary",
        variant === "toolbar" && "btui-button-toolbar",
        variant === "danger" && "btui-button-danger",
        className,
      )}
    >
      <span
        className={cx(
          "btui-button-content",
          iconOnly && "btui-button-content-icon",
        )}
      >
        {iconOnly ? (
          <>
            {renderedIcon ?? children}
            {renderedIcon && children ? (
              <span className="sr-only">{children}</span>
            ) : null}
          </>
        ) : (
          <>
            {iconPosition === "start" && renderedIcon}
            <span className="btui-button-label">{children}</span>
            {iconPosition === "end" && renderedIcon}
          </>
        )}
      </span>
    </button>,
  );
}

export interface BTTextButtonProps
  extends Omit<
    BTButtonProps,
    "icon" | "iconPosition" | "size" | "sizing" | "surface" | "type"
  > {
  height?: number;
}

/**
 * Text-only action button. Pass a width through `className` (or `fullWidth`
 * inside a grid/flex row) when several buttons need to match; with neither it
 * sizes to its own label.
 *
 * `height` overrides the shared default for a one-off. It has to be applied as
 * a custom property rather than a Tailwind `h-*` class, because shared.css is
 * unlayered and outranks `@layer utilities` — see `.btui-text-button`.
 */
export function BTTextButton({
  children,
  className,
  fullWidth = false,
  height,
  style,
  ...props
}: BTTextButtonProps) {
  return (
    <BTButton
      {...props}
      fullWidth={fullWidth}
      className={cx("btui-text-button ysabeauBold", className)}
      style={
        height == null
          ? style
          : ({
              ...style,
              "--btui-button-height": `${height}px`,
            } as CSSProperties)
      }
    >
      {children}
    </BTButton>
  );
}

export interface BTIconTextButtonProps
  extends Omit<
    BTButtonProps,
    "iconPosition" | "size" | "sizing" | "surface" | "type"
  > {
  height?: number;
}

/**
 * Text action button with an icon to the left of the label. Shares
 * `BTTextButton`'s look — pass a react-icons element (or an image `src` string)
 * as `icon`. Width and `height` behave the same way as on `BTTextButton`.
 */
export function BTIconTextButton({
  children,
  className,
  fullWidth = false,
  height,
  icon,
  style,
  ...props
}: BTIconTextButtonProps) {
  return (
    <BTButton
      {...props}
      icon={icon}
      iconPosition="start"
      fullWidth={fullWidth}
      className={cx("btui-text-button ysabeauBold", className)}
      style={
        height == null
          ? style
          : ({
              ...style,
              "--btui-button-height": `${height}px`,
            } as CSSProperties)
      }
    >
      {children}
    </BTButton>
  );
}

export interface BTPaginationProps {
  currentPage: number;
  isLastPage: boolean;
  itemCount: number;
  onPageChange: (page: number) => void;
  className?: string;
}

function BTPaginationButton({
  children,
  disabled,
  label,
  onClick,
}: {
  children: string;
  disabled: boolean;
  label: string;
  onClick: () => void;
}) {
  return (
    <BTTooltip tooltip={label}>
      <span className="inline-flex">
        <button
          onClick={onClick}
          disabled={disabled}
          aria-label={label}
          className={cx(
            "flex h-[32px] min-w-[32px] items-center justify-center px-[6px] text-xl leading-none",
            disabled
              ? "text-neutral-500 cursor-not-allowed"
              : "text-white hover:text-yellow-500",
          )}
        >
          {children}
        </button>
      </span>
    </BTTooltip>
  );
}

/**
 * First/prev/next pager with a "Page N (M items)" readout. Server-side paging
 * only knows it has reached the end when a page returns fewer than a full set,
 * so forward navigation is gated on `isLastPage` rather than a total count.
 */
export function BTPagination({
  currentPage,
  isLastPage,
  itemCount,
  onPageChange,
  className,
}: BTPaginationProps) {
  const goToPage = (page: number) => {
    if (page >= 1 && (page <= currentPage || !isLastPage)) {
      onPageChange(page);
    }
  };

  return (
    <div className={cx("flex items-center justify-center gap-2", className)}>
      <BTPaginationButton
        label="First page"
        disabled={currentPage === 1}
        onClick={() => goToPage(1)}
      >
        ««
      </BTPaginationButton>
      <BTPaginationButton
        label="Previous page"
        disabled={currentPage === 1}
        onClick={() => goToPage(currentPage - 1)}
      >
        «
      </BTPaginationButton>

      <span className="text-[15px] text-neutral-300 px-2">
        Page {currentPage}
      </span>
      <span className="text-[15px] text-neutral-500">({itemCount} items)</span>

      <BTPaginationButton
        label="Next page"
        disabled={isLastPage}
        onClick={() => goToPage(currentPage + 1)}
      >
        »
      </BTPaginationButton>
    </div>
  );
}

export interface BTChipProps
  extends HTMLAttributes<HTMLSpanElement>,
    BTTooltipTargetProps {
  surface?: "default" | "flat";
  tone?: "default" | "soft" | "highlight";
}

export function BTChip({
  children,
  className,
  surface = "default",
  title,
  tone = "default",
  tooltip,
  tooltipPlacement = "top",
  ...props
}: BTChipProps) {
  const tip = resolveTooltip({
    placement: tooltipPlacement,
    title,
    tooltip,
  });

  if (surface === "flat") {
    return tip.wrap(
      <span
        {...props}
        className={cx(
          "inline-flex items-center justify-center rounded-none  bg-black/70 text-neutral-300",
          tone === "highlight" && "border-[#6d5740]/90 text-btgold",
          className,
        )}
      >
        {children}
      </span>,
    );
  }

  return tip.wrap(
    <span
      {...props}
      className={cx(
        "lfg-chip",
        tone === "soft" && "lfg-chip-soft",
        tone === "highlight" && "lfg-chip-highlight",
        className,
      )}
    >
      {children}
    </span>,
  );
}

export type BTUITabSize = "default" | "compact";
export type BTUITabBarLength = "short" | "medium" | "long";

export interface BTUITabItem {
  value: string;
  label: ReactNode;
  icon?: ReactNode | string;
  disabled?: boolean;
  title?: string;
  className?: string;
  /** Amber dot, top-right: the tab holds something awaiting a decision. */
  badgeReview?: boolean;
  /** Green dot, top-left: the tab holds active work. */
  badgeActive?: boolean;
}

const renderBTTabsButton = (
  tab: BTUITabItem,
  value: string,
  onValueChange: (value: string) => void,
) => {
  const selected = tab.value === value;
  const icon =
    typeof tab.icon === "string" ? (
      <img className="btui-tab-icon" src={tab.icon} alt="" />
    ) : tab.icon ? (
      <span className="btui-tab-icon inline-flex items-center justify-center">
        {tab.icon}
      </span>
    ) : null;

  return (
    <BTTooltip key={tab.value} tooltip={tab.title}>
      <button
        type="button"
        role="tab"
        aria-selected={selected}
        aria-disabled={tab.disabled || undefined}
        className={cx("btui-tab", selected && "btui-tab-active", tab.className)}
        onClick={() => {
          if (!tab.disabled && tab.value !== value) {
            onValueChange(tab.value);
          }
        }}
      >
        {icon}
        <span className="btui-tab-label">{tab.label}</span>
        {tab.badgeReview && (
          <span
            className="btui-tab-badge-review btui-badge-dot btui-badge-dot-review"
            aria-hidden="true"
          />
        )}
        {tab.badgeActive && (
          <span
            className="btui-tab-badge-active btui-badge-dot btui-badge-dot-active"
            aria-hidden="true"
          />
        )}
      </button>
    </BTTooltip>
  );
};

export interface BTUITabsProps
  extends Omit<HTMLAttributes<HTMLDivElement>, "onChange"> {
  tabs: BTUITabItem[];
  value: string;
  onValueChange: (value: string) => void;
  size?: BTUITabSize;
  barLength?: BTUITabBarLength;
  fill?: boolean;
  leadingAction?: ReactNode;
  trailingAction?: ReactNode;
  tabsClassName?: string;
  closeDisabled?: boolean;
  closeLabel?: string;
  onClose?: () => void;
}

export function BTTabs({
  barLength = "medium",
  className,
  closeDisabled = false,
  closeLabel = "Close",
  fill = false,
  leadingAction,
  onClose,
  onValueChange,
  size = "default",
  tabs,
  tabsClassName,
  trailingAction,
  value,
  ...props
}: BTUITabsProps) {
  return (
    <div
      {...props}
      className={cx(
        "btui-tabs",
        size === "compact" && "btui-tabs-compact",
        `btui-tabs-${barLength}`,
        fill && "btui-tabs-fill",
        isCompanionWindow && "btui-tabs-companion",
        className,
      )}
    >
      {leadingAction && <div className="btui-tabs-action">{leadingAction}</div>}
      <div
        className={cx("btui-tabs-content btui-tabs-tabs", tabsClassName)}
        role="tablist"
      >
        {tabs.map((tab) => renderBTTabsButton(tab, value, onValueChange))}
      </div>
      {(trailingAction || onClose) && <div className="btui-tabs-spacer" />}
      {trailingAction && (
        <div className="btui-tabs-action">{trailingAction}</div>
      )}
      {onClose && (
        <button
          type="button"
          aria-label={closeLabel}
          className="btui-tabs-close"
          disabled={closeDisabled}
          onClick={onClose}
        />
      )}
    </div>
  );
}

export type BTTabsProps = BTUITabsProps;

export function BTUITabs(props: BTUITabsProps) {
  return <BTTabs {...props} />;
}

const renderBTTabsNButton = (
  tab: BTUITabItem,
  value: string,
  onValueChange: (value: string) => void,
  onTabIntent?: (value: string) => void,
) => {
  const selected = tab.value === value;
  const icon =
    typeof tab.icon === "string" ? (
      <img className="btui-tabs-n-tab-icon" src={tab.icon} alt="" />
    ) : tab.icon ? (
      <span className="btui-tabs-n-tab-icon inline-flex items-center justify-center">
        {tab.icon}
      </span>
    ) : null;

  return (
    <BTTooltip key={tab.value} tooltip={tab.title}>
      <button
        type="button"
        role="tab"
        aria-selected={selected}
        aria-disabled={tab.disabled || undefined}
        className={cx(
          "btui-tabs-n-tab",
          selected && "btui-tabs-n-tab-active",
          tab.className,
        )}
        onMouseEnter={() => onTabIntent?.(tab.value)}
        onFocus={() => onTabIntent?.(tab.value)}
        onPointerDown={() => onTabIntent?.(tab.value)}
        onClick={() => {
          if (!tab.disabled && tab.value !== value) {
            onValueChange(tab.value);
          }
        }}
      >
        {icon}
        <span className="btui-tabs-n-tab-label">{tab.label}</span>
        {tab.badgeReview && (
          <span
            className="btui-tabs-n-tab-badge-review btui-badge-dot btui-badge-dot-review"
            aria-hidden="true"
          />
        )}
        {tab.badgeActive && (
          <span
            className="btui-tabs-n-tab-badge-active btui-badge-dot btui-badge-dot-active"
            aria-hidden="true"
          />
        )}
      </button>
    </BTTooltip>
  );
};

export interface BTTabsNProps
  extends Omit<BTUITabsProps, "barLength" | "size"> {
  bare?: boolean;
  /** Start loading a tab's content when the user is likely to select it. */
  onTabIntent?: (value: string) => void;
}

export function BTTabsN({
  bare = false,
  className,
  closeDisabled = false,
  closeLabel = "Close",
  fill = false,
  leadingAction,
  onClose,
  onTabIntent,
  onValueChange,
  tabs,
  tabsClassName,
  trailingAction,
  value,
  ...props
}: BTTabsNProps) {
  return (
    <div
      {...props}
      className={cx(
        "btui-tabs-n",
        bare && "btui-tabs-n-bare",
        fill && "btui-tabs-n-fill",
        isCompanionWindow && "btui-tabs-n-companion",
        className,
      )}
    >
      {leadingAction && (
        <div className="btui-tabs-n-action">{leadingAction}</div>
      )}
      <div
        className={cx("btui-tabs-n-content btui-tabs-n-tabs", tabsClassName)}
        role="tablist"
      >
        {tabs.map((tab) =>
          renderBTTabsNButton(tab, value, onValueChange, onTabIntent),
        )}
      </div>
      {(trailingAction || onClose) && <div className="btui-tabs-n-spacer" />}
      {trailingAction && (
        <div className="btui-tabs-n-action">{trailingAction}</div>
      )}
      {onClose && (
        <button
          type="button"
          aria-label={closeLabel}
          className="btui-tabs-n-close"
          disabled={closeDisabled}
          onClick={onClose}
        />
      )}
    </div>
  );
}

export interface BTVerticalTabsProps
  extends Omit<HTMLAttributes<HTMLDivElement>, "onChange"> {
  tabs: BTUITabItem[];
  value: string;
  onValueChange: (value: string) => void;
  size?: BTUITabSize;
  fill?: boolean;
  tabsClassName?: string;
}

export function BTVerticalTabs({
  className,
  fill = false,
  onValueChange,
  size = "default",
  tabs,
  tabsClassName,
  value,
  ...props
}: BTVerticalTabsProps) {
  return (
    <div
      {...props}
      className={cx(
        "btui-vertical-tabs",
        size === "compact" && "btui-tabs-compact btui-vertical-tabs-compact",
        fill && "btui-vertical-tabs-fill",
        isCompanionWindow && "btui-vertical-tabs-companion",
        className,
      )}
    >
      <div
        className={cx("btui-vertical-tabs-list", tabsClassName)}
        role="tablist"
        aria-orientation="vertical"
      >
        {tabs.map((tab) => renderBTTabsButton(tab, value, onValueChange))}
      </div>
    </div>
  );
}

export interface BTTabStripProps extends HTMLAttributes<HTMLDivElement> {
  align?: "start" | "end" | "between";
}

export function BTTabStrip({
  align = "start",
  children,
  className,
  ...props
}: BTTabStripProps) {
  return (
    <div
      {...props}
      className={cx(
        "bt-tab-strip",
        align === "end" && "bt-tab-strip-end",
        align === "between" && "bt-tab-strip-between",
        className,
      )}
    >
      {children}
    </div>
  );
}

export interface BTTabButtonProps
  extends ButtonHTMLAttributes<HTMLButtonElement> {
  selected?: boolean;
  compact?: boolean;
  surface?: "default" | "flat";
}

export function BTTabButton({
  children,
  className,
  compact = false,
  selected = false,
  surface = "default",
  ...props
}: BTTabButtonProps) {
  return (
    <button
      {...props}
      className={cx(
        "btui-tab",
        surface === "flat" && "uppercase",
        selected && "btui-tab-active",
        compact && "btui-tab-compact",
        className,
      )}
    >
      <span className="relative z-[1] inline-flex items-center justify-center gap-[6px]">
        {children}
      </span>
    </button>
  );
}

export interface BTClientTabButtonProps
  extends ButtonHTMLAttributes<HTMLButtonElement> {
  selected?: boolean;
}

export function BTClientTabButton({
  children,
  className,
  selected = false,
  ...props
}: BTClientTabButtonProps) {
  return (
    <button
      {...props}
      className={cx(
        "bt-client-tab-button charCreationButton",
        selected && "current",
        className,
      )}
    >
      <span className="text">{children}</span>
    </button>
  );
}

export interface BTListRowProps extends HTMLAttributes<HTMLDivElement> {
  compact?: boolean;
  selected?: boolean;
  surface?: "default" | "flat" | "embedded";
}

export function BTListRow({
  children,
  className,
  compact = false,
  selected = false,
  surface = "default",
  ...props
}: BTListRowProps) {
  if (surface !== "default") {
    return (
      <div
        {...props}
        className={cx(
          "flex w-full items-center gap-2 text-left transition-colors",
          !isCompanionWindow && "border-b last:border-b-0",
          compact
            ? "min-h-[27px] px-2 py-[3px] text-[13px]"
            : "min-h-[34px] px-3 py-2 text-sm",
          surface === "flat"
            ? "border-neutral-900 bg-black/55 text-neutral-300"
            : "border-[#262626]/70 bg-black/25 text-neutral-200",
          selected &&
            "bg-neutral-900 text-yellow-200 shadow-[inset_3px_0_0_rgba(226,191,129,0.78)]",
          className,
        )}
      >
        {children}
      </div>
    );
  }

  return (
    <div
      {...props}
      className={cx(
        "bt-list-row",
        compact && "bt-list-row-compact",
        selected && "bt-list-row-selected",
        className,
      )}
    >
      {children}
    </div>
  );
}

export interface BTListRowButtonProps
  extends ButtonHTMLAttributes<HTMLButtonElement> {
  compact?: boolean;
  selected?: boolean;
  surface?: "default" | "flat" | "embedded";
}

export function BTListRowButton({
  children,
  className,
  compact = false,
  selected = false,
  surface = "default",
  ...props
}: BTListRowButtonProps) {
  if (surface !== "default") {
    return (
      <button
        {...props}
        className={cx(
          "flex w-full items-center gap-2 text-left transition-colors disabled:cursor-not-allowed disabled:opacity-45",
          !isCompanionWindow && "border-b last:border-b-0",
          compact
            ? "min-h-[27px] px-2 py-[3px] text-[13px]"
            : "min-h-[34px] px-3 py-2 text-sm",
          surface === "flat"
            ? "border-neutral-900 bg-black/55 text-neutral-300 hover:bg-neutral-900 hover:text-white"
            : "border-[#262626]/70 bg-black/25 text-neutral-200 hover:border-[#4a4540]/80 hover:bg-black/45 hover:text-white",
          selected &&
            "border-[#4a4540]/80 bg-neutral-900 text-yellow-200 shadow-[inset_3px_0_0_rgba(226,191,129,0.78)]",
          className,
        )}
      >
        {children}
      </button>
    );
  }

  return (
    <button
      {...props}
      className={cx(
        "bt-list-row bt-list-row-button",
        compact && "bt-list-row-compact",
        selected && "bt-list-row-selected",
        className,
      )}
    >
      {children}
    </button>
  );
}

export interface BTItemSlotProps extends HTMLAttributes<HTMLDivElement> {
  background?: string;
  size?: number;
  surface?: "default" | "flat";
}

export function BTItemSlot({
  background,
  className,
  size = 32,
  surface = "default",
  style,
  ...props
}: BTItemSlotProps) {
  return (
    <div
      {...props}
      className={cx(
        "bt-item-slot",
        surface === "flat" &&
          cx(
            "rounded-none bg-black/70 shadow-[inset_0_0_0_1px_rgba(0,0,0,0.8)]",
            isCompanionWindow ? "border-[#242424]" : "border-neutral-700/90",
          ),
        className,
      )}
      style={{
        width: `${size}px`,
        height: `${size}px`,
        background,
        ...style,
      }}
    />
  );
}

export interface BTProgressBarProps extends HTMLAttributes<HTMLDivElement> {
  fillClassName?: string;
  label?: ReactNode;
  percent: number;
  surface?: "default" | "flat" | "embedded";
}

export function BTProgressBar({
  className,
  fillClassName,
  label,
  percent,
  surface = "default",
  ...props
}: BTProgressBarProps) {
  const clampedPercent = Math.max(0, Math.min(100, percent));

  return (
    <div
      {...props}
      className={cx(
        "bt-progress",
        surface !== "default" && "rounded-nfone  bg-black/80 shadow-none",
        surface === "embedded" && "border-[#4a4540]/70 bg-black/35",
        className,
      )}
    >
      <div
        className={cx(
          "bt-progress-fill",
          surface !== "default" &&
            "bg-[linear-gradient(90deg,rgba(88,28,135,0.72),rgba(109,40,217,0.42)_72%,rgba(109,40,217,0.08))] shadow-none",
          fillClassName,
        )}
        style={{ width: `${clampedPercent}%` }}
      />
      {label != null && <div className="bt-progress-label">{label}</div>}
    </div>
  );
}

export function BTSectionLabel({
  children,
  className,
  ...props
}: HTMLAttributes<HTMLDivElement>) {
  return (
    <div {...props} className={cx("bt-section-label", className)}>
      {children}
    </div>
  );
}

export interface BTSegmentedOption<T extends string> {
  value: T;
  label: ReactNode;
  disabled?: boolean;
  /** Overrides the active label colour, e.g. to tint an option by kind. */
  activeClassName?: string;
}

export interface BTSegmentedProps<T extends string> {
  value: T;
  options: BTSegmentedOption<T>[];
  onValueChange: (value: T) => void;
  /** Stretch the options to fill the row. */
  fill?: boolean;
  size?: "default" | "compact";
  className?: string;
  "aria-label"?: string;
}

/**
 * A small pill switcher for choosing one of a few views or options in place —
 * the group planner's "Find a group / Find players / My plans" look. Use
 * `BTTabsN` for top-level window tabs instead.
 */
export function BTSegmented<T extends string>({
  value,
  options,
  onValueChange,
  fill = false,
  size = "default",
  className,
  "aria-label": ariaLabel,
}: BTSegmentedProps<T>) {
  return (
    <div
      role="radiogroup"
      aria-label={ariaLabel}
      className={cx(
        "flex gap-1 rounded-md border border-neutral-700 bg-neutral-950 p-1",
        fill ? "w-full" : "w-fit",
        className,
      )}
    >
      {options.map((option) => {
        const active = option.value === value;
        return (
          <button
            key={option.value}
            type="button"
            role="radio"
            aria-checked={active}
            disabled={option.disabled}
            onClick={() => onValueChange(option.value)}
            className={cx(
              "truncate rounded transition-colors disabled:cursor-not-allowed disabled:opacity-45",
              size === "compact"
                ? "px-2.5 py-1 text-[13px]"
                : "px-3 py-1.5 text-[14px]",
              fill && "min-w-0 flex-1",
              active
                ? cx("bg-neutral-700 text-white", option.activeClassName)
                : "text-neutral-400 hover:text-neutral-200",
            )}
          >
            {option.label}
          </button>
        );
      })}
    </div>
  );
}

export interface BTMenuButtonProps
  extends ButtonHTMLAttributes<HTMLButtonElement>,
    BTTooltipTargetProps {
  compact?: boolean;
  surface?: "default" | "flat" | "ghost" | "embedded";
}

function BTMenuButtonBase(
  {
    children,
    className,
    compact = false,
    surface = "default",
    title,
    tooltip,
    tooltipPlacement = "top",
    ...props
  }: BTMenuButtonProps,
  ref: ForwardedRef<HTMLButtonElement>,
) {
  const tip = resolveTooltip({
    disabled: props.disabled,
    placement: tooltipPlacement,
    title,
    tooltip,
  });

  if (surface !== "default") {
    return tip.wrap(
      <button
        {...props}
        ref={ref}
        className={cx(
          "inline-flex items-center justify-center gap-[5px] rounded-none text-[13px] text-neutral-200 transition-colors hover:text-white disabled:cursor-default disabled:opacity-50",
          compact ? "min-h-[24px] px-[7px]" : "min-h-[28px] px-[9px]",
          surface === "ghost"
            ? "border-0 bg-transparent"
            : isCompanionWindow
              ? "border border-[#242424] bg-black/80 hover:border-[#3a3a3a] hover:bg-neutral-900"
              : "border border-neutral-700/90 bg-black/80 hover:border-neutral-500 hover:bg-neutral-900",
          surface === "embedded" &&
            "border-[#4a4540]/70 bg-black/35 hover:bg-black/50",
          className,
        )}
      >
        {children}
      </button>,
    );
  }

  return tip.wrap(
    <button
      {...props}
      ref={ref}
      className={cx(
        "bt-menu-button",
        compact && "bt-menu-button-compact",
        className,
      )}
    >
      {children}
    </button>,
  );
}

export const BTMenuButton = forwardRef(BTMenuButtonBase);

function BTMenuItemsBase(
  {
    children,
    className,
    surface = "default",
    ...props
  }: HTMLAttributes<HTMLDivElement> & { surface?: "default" | "flat" },
  ref: ForwardedRef<HTMLDivElement>,
) {
  return (
    <div
      {...props}
      ref={ref}
      className={cx(
        "bt-menu-items",
        surface === "flat" &&
          "rounded-none border-neutral-700/90 bg-black shadow-[0_14px_30px_rgba(0,0,0,0.48)]",
        className,
      )}
    >
      {children}
    </div>
  );
}

export const BTMenuItems = forwardRef(BTMenuItemsBase);

export function BTMenuItemButton({
  children,
  className,
  type = "button",
  ...props
}: ButtonHTMLAttributes<HTMLButtonElement>) {
  return (
    <button
      {...props}
      type={type}
      className={cx(
        "bt-menu-item-button flex h-[26px] w-full items-center justify-center whitespace-nowrap px-[8px] text-center text-[13px] leading-none text-neutral-100 transition-colors hover:bg-neutral-900 hover:text-white focus:bg-neutral-900 focus:text-white focus:outline-none data-[focus]:bg-neutral-900 data-[focus]:text-white",
        className,
      )}
    >
      {children}
    </button>
  );
}

export interface BTSelectOption<T> {
  value: T;
  label: ReactNode;
  disabled?: boolean;
}

export interface BTSelectProps<T> {
  value: T;
  options: ReadonlyArray<BTSelectOption<T>>;
  onChange: (value: T) => void;
  disabled?: boolean;
  /** Shown when `value` matches no option. */
  placeholder?: ReactNode;
  /** Trigger classes. Pass whatever the field it replaces wore. */
  className?: string;
  menuClassName?: string;
  ariaLabel?: string;
}

/**
 * A drop-down list, and the only kind BTUI may use.
 *
 * A native `<select>` is not an option in any screen that can be opened in
 * game: CEF paints the page offscreen into the game's back buffer, and the
 * platform's own option popup is a separate window with no surface to appear
 * on. It still receives the clicks, so such a list is fully operable and
 * completely invisible — the worst way for a control to fail. This one is
 * ordinary markup and therefore renders wherever the page does.
 *
 * The list is anchored rather than absolutely positioned, so a trigger inside a
 * scrolling pane or a fixed-size window does not clip it.
 */
export function BTSelect<T extends string | number>({
  value,
  options,
  onChange,
  disabled = false,
  placeholder,
  className,
  menuClassName,
  ariaLabel,
}: BTSelectProps<T>) {
  const selected = options.find((option) => option.value === value);

  return (
    // Menu renders no element of its own, so the trigger takes the layout slot
    // its call site laid out for the field it replaces. Nothing here has to be
    // a containing block either: an anchored list is positioned against the
    // trigger and portalled out, which is what keeps it clear of the scrolling
    // panes and fixed-size windows these fields sit in.
    <Menu>
      <MenuButton
        aria-label={ariaLabel}
        disabled={disabled}
        className={cx(
          "flex min-w-0 items-center justify-between gap-[6px] text-left disabled:cursor-not-allowed disabled:opacity-50",
          className,
        )}
      >
        <span className="min-w-0 flex-1 truncate">
          {selected ? selected.label : placeholder}
        </span>
        <span aria-hidden="true" className="shrink-0 text-[11px] opacity-70">
          ▾
        </span>
      </MenuButton>
      <MenuItems
        as={BTMenuItems}
        surface="flat"
        anchor={{ to: "bottom start", gap: 2 }}
        className={cx(
          // Above the z-[99990] modals windows portal over their own content,
          // and below the toasts at 999999.
          "custom-scrollbar z-[99999] max-h-[260px] w-(--button-width) min-w-[150px] overflow-y-auto p-[2px]",
          menuClassName,
        )}
      >
        {options.map((option) => (
          <MenuItem key={String(option.value)} disabled={option.disabled}>
            {({ focus }) => (
              <BTMenuItemButton
                data-focus={focus ? "" : undefined}
                disabled={option.disabled}
                className={cx(
                  "justify-start text-left",
                  option.value === value && "text-btgold",
                )}
                onClick={() => onChange(option.value)}
              >
                {option.label}
              </BTMenuItemButton>
            )}
          </MenuItem>
        ))}
      </MenuItems>
    </Menu>
  );
}

export function BTTextField({
  className,
  surface = "default",
  ...props
}: InputHTMLAttributes<HTMLInputElement> & {
  surface?: "default" | "flat" | "embedded";
}) {
  return (
    <input
      {...props}
      className={cx(
        surface === "flat" &&
          "rounded-none border-neutral-700/90 bg-black/80 shadow-none",
        surface === "embedded" &&
          "rounded-none border-[#4a4540]/70 bg-black/35 shadow-none",
        className,
      )}
    />
  );
}

export interface BTSearchFieldProps
  extends InputHTMLAttributes<HTMLInputElement> {
  containerClassName?: string;
  onSearch?: (value: string) => void;
  ref?: Ref<HTMLInputElement>;
}

/**
 * Search box with the magnifier sitting inside the field. Give the width to
 * `containerClassName` — the input fills it.
 *
 * `onSearch` fires on Enter. Omit it for a field that filters as you type;
 * pass it when the search only runs on demand.
 */
export function BTSearchField({
  className,
  containerClassName,
  onKeyDown,
  onSearch,
  placeholder = "Search",
  ...props
}: BTSearchFieldProps) {
  return (
    <div className={cx("relative", containerClassName)}>
      <svg
        viewBox="0 0 24 24"
        aria-hidden="true"
        className="pointer-events-none absolute left-[12px] top-1/2 z-[1] h-[18px] w-[18px] -translate-y-1/2 text-neutral-500"
      >
        <circle
          cx="11"
          cy="11"
          r="6.5"
          fill="none"
          stroke="currentColor"
          strokeWidth="1.8"
        />
        <path
          d="M16 16l4 4"
          fill="none"
          stroke="currentColor"
          strokeWidth="1.8"
          strokeLinecap="round"
        />
      </svg>
      <BTInput
        {...props}
        placeholder={placeholder}
        className={cx("bt-field w-full pl-[38px]", className)}
        onKeyDown={(event) => {
          onKeyDown?.(event);
          if (event.key === "Enter" && !event.defaultPrevented) {
            onSearch?.(event.currentTarget.value);
          }
        }}
      />
    </div>
  );
}

export function BTTextArea({
  className,
  surface = "default",
  ...props
}: TextareaHTMLAttributes<HTMLTextAreaElement> & {
  surface?: "default" | "flat" | "embedded";
}) {
  return (
    <textarea
      {...props}
      className={cx(
        "lfg-field",
        surface === "flat" &&
          "rounded-none border-neutral-700/90 bg-black/80 shadow-none",
        surface === "embedded" &&
          "rounded-none border-[#4a4540]/70 bg-black/35 shadow-none",
        className,
      )}
    />
  );
}
